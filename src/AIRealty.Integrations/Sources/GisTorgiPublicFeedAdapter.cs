using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using AIRealty.Application.Abstractions;
using AIRealty.Application.Contracts;

namespace AIRealty.Integrations.Sources;

public sealed class GisTorgiPublicFeedAdapter(HttpClient httpClient) : ISourceAdapter
{
    public const string PublicFeedUrl = "https://raw.githubusercontent.com/w6214767-hash/reestrscan-open-data/main/public/feed-v1.json";
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromHours(6);
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private IReadOnlyList<RawListingRecord>? _cachedRecords;
    private string? _feedVersion;
    private DateTimeOffset _cacheExpiresUtc;

    public string Key => "gis-torgi-open-data";
    public string DisplayName => "ГИС Торги — открытая выгрузка";

    public async Task<SourceFetchBatch> FetchAsync(SourceFetchRequest request, CancellationToken cancellationToken)
    {
        await EnsureFeedLoadedAsync(cancellationToken);
        var records = _cachedRecords ?? throw new InvalidOperationException("The public GIS Torgi feed was not loaded.");
        var version = _feedVersion ?? throw new InvalidOperationException("The public GIS Torgi feed has no version.");
        var offset = ReadOffset(request.ContinuationCursor, version);
        if (offset > records.Count) offset = 0;
        var page = records.Skip(offset).Take(Math.Clamp(request.PageSize, 1, 100)).ToArray();
        var nextOffset = offset + page.Length;
        var hasMore = nextOffset < records.Count;
        return new SourceFetchBatch(page,
            hasMore ? $"{version}|{nextOffset.ToString(CultureInfo.InvariantCulture)}" : null,
            hasMore, []);
    }

    private async Task EnsureFeedLoadedAsync(CancellationToken cancellationToken)
    {
        if (_cachedRecords is not null && DateTimeOffset.UtcNow < _cacheExpiresUtc) return;
        await _loadLock.WaitAsync(cancellationToken);
        try
        {
            if (_cachedRecords is not null && DateTimeOffset.UtcNow < _cacheExpiresUtc) return;
            using var request = new HttpRequestMessage(HttpMethod.Get, PublicFeedUrl);
            request.Headers.UserAgent.ParseAdd("AI-REALTY/1.0 (+https://github.com/cosmlool/AI-REALTY)");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var version = ReadString(root, "generated_at");
            if (string.IsNullOrWhiteSpace(version) ||
                !DateTimeOffset.TryParse(version, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var observedAt))
                throw new InvalidDataException("The public GIS Torgi feed has a missing or invalid generated_at timestamp.");
            if (!root.TryGetProperty("lots", out var lots) || lots.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("The public GIS Torgi feed does not contain a lots array.");

            var eligible = lots.EnumerateArray()
                .Where(lot => lot.ValueKind == JsonValueKind.Object)
                .Where(lot => ReadString(lot, "category") is "commercial" or "parking")
                .Where(lot => ReadString(lot, "region") is "moskva" or "moskovskaya-oblast")
                .Where(lot => ReadString(lot, "status") == "accepting")
                .Select(lot => new { Lot = lot, Url = ReadString(lot, "source_url") })
                .Where(item => IsOfficialNoticeUrl(item.Url))
                .ToArray();

            // One official notice can contain several auction lots. The local
            // Listing schema has one unique source URL per source, so combine
            // lots from the same notice into one listing and preserve every lot
            // in sourcePayload rather than inserting conflicting duplicate URLs.
            var records = new List<RawListingRecord>();
            foreach (var group in eligible.GroupBy(x => x.Url!, StringComparer.OrdinalIgnoreCase))
            {
                var groupLots = group.Select(x => x.Lot).ToArray();
                var first = groupLots[0];
                var externalId = ReadString(first, "procedure_id") ?? ReadString(first, "external_id");
                if (string.IsNullOrWhiteSpace(externalId)) continue;

                var assets = groupLots.SelectMany(lot =>
                    lot.TryGetProperty("assets", out var assetArray) && assetArray.ValueKind == JsonValueKind.Array
                        ? assetArray.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object)
                        : Enumerable.Empty<JsonElement>()).ToArray();

                var addresses = assets.Select(x => ReadString(x, "address"))
                    .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

                var singleAsset = groupLots.Length == 1 && assets.Length == 1
                    ? assets[0] : (JsonElement?)null;
                var area = singleAsset.HasValue ? ToHundredths(ReadDecimal(singleAsset.Value, "area_m2")) : null;
                var latitude = singleAsset.HasValue ? ToCoordinateE6(ReadDecimal(singleAsset.Value, "latitude"), true) : null;
                var longitude = singleAsset.HasValue ? ToCoordinateE6(ReadDecimal(singleAsset.Value, "longitude"), false) : null;

                var transactions = groupLots.Select(x => ReadString(x, "transaction"))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var dealType = transactions.Length == 1 ? transactions[0] switch
                {
                    "sale" => "Sale",
                    "lease" or "rent" => "Lease",
                    _ => "Unknown"
                } : "Unknown";

                var categories = groupLots.Select(x => ReadString(x, "category"))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var propertyType = categories.Length == 1 && categories[0] == "parking"
                    ? "Машино-место"
                    : categories.Length == 1 ? "Коммерческая недвижимость"
                    : "Составной лот коммерческой недвижимости";

                var priceMinor = groupLots.Length == 1 ? ReadInt64(first, "price_minor") : null;
                var titles = groupLots.Select(x => ReadString(x, "title")).Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
                var title = groupLots.Length == 1
                    ? titles.FirstOrDefault() ?? $"Лот торгов {externalId}"
                    : $"{titles.FirstOrDefault() ?? $"Лот торгов {externalId}"} (+{groupLots.Length - 1} лотов в извещении)";
                var descriptions = groupLots.Select(x =>
                {
                    var lotTitle = ReadString(x, "title");
                    var description = ReadString(x, "description");
                    return string.Join(": ", new[] { lotTitle, description }.Where(v => !string.IsNullOrWhiteSpace(v)));
                }).Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
                var descriptionText = descriptions.Length == 0 ? null : string.Join(Environment.NewLine + Environment.NewLine, descriptions);

                var payload = JsonSerializer.Serialize(new
                {
                    title,
                    description = descriptionText,
                    dealType,
                    propertyType,
                    listingStatus = "Active",
                    priceMinor,
                    currencyCode = priceMinor.HasValue ? "RUB" : null,
                    pricePeriod = priceMinor.HasValue ? (dealType == "Sale" ? "Total" : "Unknown") : null,
                    areaHundredthsSqm = area,
                    floor = (string?)null,
                    floorsTotal = (int?)null,
                    addressText = addresses.Length == 0 ? null : string.Join("; ", addresses),
                    region = ReadString(first, "region_name"),
                    city = (string?)null,
                    district = ReadString(first, "municipality_name"),
                    latitudeE6 = latitude,
                    longitudeE6 = longitude,
                    sourceFeedUrl = PublicFeedUrl,
                    sourcePayload = groupLots.Select(x => x.Clone()).ToArray()
                });

                var sourceUpdatedAt = groupLots.Select(x => ReadDate(x, "source_updated_at"))
                    .Where(x => x.HasValue).Select(x => x!.Value).DefaultIfEmpty().Max();
                records.Add(new RawListingRecord(externalId, group.Key, payload, observedAt, null,
                    sourceUpdatedAt == default ? null : sourceUpdatedAt));
            }

            _cachedRecords = records;
            _feedVersion = version;
            _cacheExpiresUtc = DateTimeOffset.UtcNow.Add(CacheLifetime);
        }
        finally { _loadLock.Release(); }
    }

    private static int ReadOffset(string? cursor, string version)
    {
        if (string.IsNullOrWhiteSpace(cursor)) return 0;
        var separator = cursor.LastIndexOf('|');
        if (separator <= 0 ||
            !int.TryParse(cursor[(separator + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var offset) ||
            offset < 0) return 0;
        return string.Equals(cursor[..separator], version, StringComparison.Ordinal) ? offset : 0;
    }

    private static bool IsOfficialNoticeUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
        (uri.Host.Equals("torgi.gov.ru", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.EndsWith(".torgi.gov.ru", StringComparison.OrdinalIgnoreCase));

    private static string? ReadString(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String) return null;
        var result = value.GetString()?.Trim();
        return string.IsNullOrWhiteSpace(result) ? null : result;
    }

    private static long? ReadInt64(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)) return number;
        if (value.ValueKind == JsonValueKind.String &&
            long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number)) return number;
        return null;
    }

    private static decimal? ReadDecimal(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number)) return number;
        if (value.ValueKind == JsonValueKind.String &&
            decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out number)) return number;
        return null;
    }

    private static long? ToHundredths(decimal? area) =>
        !area.HasValue || area.Value <= 0 ? null :
            decimal.ToInt64(decimal.Round(area.Value * 100m, 0, MidpointRounding.AwayFromZero));

    private static int? ToCoordinateE6(decimal? coordinate, bool latitude)
    {
        if (!coordinate.HasValue) return null;
        var min = latitude ? -90m : -180m;
        var max = latitude ? 90m : 180m;
        if (coordinate.Value < min || coordinate.Value > max) return null;
        return decimal.ToInt32(decimal.Round(coordinate.Value * 1_000_000m, 0, MidpointRounding.AwayFromZero));
    }

    private static DateTimeOffset? ReadDate(JsonElement element, string property)
    {
        var value = ReadString(element, property);
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date) ? date : null;
    }
}
