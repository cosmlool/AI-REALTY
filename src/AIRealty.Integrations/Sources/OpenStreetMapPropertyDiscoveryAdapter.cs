using AIRealty.Application.Abstractions;
using AIRealty.Application.Contracts;

namespace AIRealty.Integrations.Sources;

/// <summary>
/// Exposes the disk-scanned OSM regional extract through the common paged property-discovery contract.
/// The scanner emits only features inside the validated Moscow and Moscow Oblast administrative polygons.
/// </summary>
public sealed class OpenStreetMapPropertyDiscoveryAdapter(
    OpenStreetMapPbfDownloader downloader,
    OpenStreetMapPbfFeatureScanner scanner) : IPropertyDiscoveryAdapter
{
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private IReadOnlyList<PropertyDiscoveryRecord>? _records;
    private string? _loadedMd5;

    public string Key => "openstreetmap-central-fed-district";
    public string DisplayName => "OpenStreetMap — коммерческие объекты Москвы и Московской области";

    public async Task<DiscoveryPage<PropertyDiscoveryRecord>> DiscoverAsync(
        PropertyDiscoveryRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureRecordsLoadedAsync(cancellationToken);

        var checksum = _loadedMd5 ?? throw new InvalidOperationException("The OpenStreetMap snapshot is not initialized.");
        var records = _records ?? throw new InvalidOperationException("The OpenStreetMap feature list is not initialized.");
        var offset = ReadOffset(request.ContinuationCursor, checksum);
        if (offset > records.Count)
            throw new InvalidDataException("The OpenStreetMap continuation cursor is outside the current snapshot.");

        var pageSize = Math.Clamp(request.PageSize, 1, 100);
        var page = records.Skip(offset).Take(pageSize).ToArray();
        var nextOffset = offset + page.Length;
        var hasMore = nextOffset < records.Count;
        return new DiscoveryPage<PropertyDiscoveryRecord>(
            page,
            hasMore ? $"{checksum}|{nextOffset.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : null,
            hasMore,
            []);
    }

    private async Task EnsureRecordsLoadedAsync(CancellationToken cancellationToken)
    {
        // Keep one verified snapshot for the whole import session. Do not re-download
        // the checksum or hash the 800+ MB PBF for every 100-record page.
        if (_records is not null)
            return;

        await _loadLock.WaitAsync(cancellationToken);
        try
        {
            var download = await downloader.EnsureLatestAsync(cancellationToken);
            if (_records is not null && string.Equals(_loadedMd5, download.Md5, StringComparison.OrdinalIgnoreCase))
                return;

            var records = new List<PropertyDiscoveryRecord>();
            var workingDirectory = Path.Combine(Path.GetDirectoryName(download.FilePath)!, "scan-work");
            await scanner.ScanAsync(
                download.FilePath,
                workingDirectory,
                DateTimeOffset.UtcNow,
                (feature, _) =>
                {
                    records.Add(new PropertyDiscoveryRecord(
                        feature.ExternalRecordId,
                        feature.SourceUrl,
                        feature.DisplayName,
                        feature.PropertyType,
                        null,
                        null,
                        null,
                        null,
                        feature.LatitudeE6,
                        feature.LongitudeE6,
                        null,
                        feature.RawJson,
                        feature.ObservedAtUtc));
                    return Task.CompletedTask;
                },
                cancellationToken);

            _records = records;
            _loadedMd5 = download.Md5;
        }
        finally
        {
            _loadLock.Release();
        }
    }

    private static int ReadOffset(string? cursor, string checksum)
    {
        if (string.IsNullOrWhiteSpace(cursor))
            return 0;

        var separator = cursor.LastIndexOf('|');
        if (separator <= 0 ||
            !string.Equals(cursor[..separator], checksum, StringComparison.OrdinalIgnoreCase) ||
            !int.TryParse(cursor[(separator + 1)..], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var offset) ||
            offset < 0)
            return 0;

        return offset;
    }
}
