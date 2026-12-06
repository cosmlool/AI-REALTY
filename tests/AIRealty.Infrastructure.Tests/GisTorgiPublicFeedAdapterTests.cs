using System.Net;
using System.Text;
using AIRealty.Application.Contracts;
using AIRealty.Application.Services;
using AIRealty.Integrations.Sources;
using Xunit;

namespace AIRealty.Infrastructure.Tests;

public sealed class GisTorgiPublicFeedAdapterTests
{
    [Fact]
    public async Task MapsCommercialLotIntoUniversalListingPayloadAndPreservesOfficialNotice()
    {
        using var client = CreateClient(FeedV1);
        var adapter = new GisTorgiPublicFeedAdapter(client);
        var batch = await adapter.FetchAsync(new SourceFetchRequest(1, null, null, null, 100), CancellationToken.None);

        var record = batch.Records.Single(x => x.ExternalId == "commercial-1");
        Assert.Equal("commercial-1", record.ExternalId);
        Assert.Equal("https://torgi.gov.ru/new/public/notices/view/commercial-1", record.SourceUrl);
        var normalized = new ListingPayloadNormalizer().Normalize(record.RawJson);
        Assert.True(normalized.IsValid);
        Assert.Equal("Sale", normalized.Fields!.DealType);
        Assert.Equal("RUB", normalized.Fields.CurrencyCode);
        Assert.Equal(12_500_000L, normalized.Fields.PriceMinor);
        Assert.Equal(12_550L, normalized.Fields.AreaHundredthsSqm);
        Assert.Equal("Москва", normalized.Fields.Region);
        Assert.Equal(55_750_000, normalized.Fields.LatitudeE6);
        Assert.Contains("sourcePayload", record.RawJson!);
    }

    [Fact]
    public async Task PaginatesAndOnlyIncludesMoscowAndMoscowOblastCommercialOrParkingLots()
    {
        using var client = CreateClient(FeedV1);
        var adapter = new GisTorgiPublicFeedAdapter(client);
        var first = await adapter.FetchAsync(new SourceFetchRequest(1, null, null, null, 1), CancellationToken.None);
        Assert.Single(first.Records);
        Assert.True(first.HasMore);
        Assert.EndsWith("|1", first.NextCursor!);

        var second = await adapter.FetchAsync(
            new SourceFetchRequest(1, null, first.NextCursor, null, 1), CancellationToken.None);
        Assert.Single(second.Records);
        Assert.False(second.HasMore);
        Assert.Null(second.NextCursor);
        Assert.Equal("parking-1", second.Records[0].ExternalId);
    }

    [Fact]
    public async Task RestartsFromFirstRecordWhenCursorBelongsToOlderFeedSnapshot()
    {
        using var client = CreateClient(FeedV1);
        var adapter = new GisTorgiPublicFeedAdapter(client);
        var batch = await adapter.FetchAsync(
            new SourceFetchRequest(1, null, "2026-12-05T00:00:00Z|1", null, 1),
            CancellationToken.None);
        Assert.Equal("commercial-1", batch.Records[0].ExternalId);
    }

    [Fact]
    public async Task GroupsSeveralLotsFromTheSameOfficialNoticeWithoutLosingRawLots()
    {
        using var client = CreateClient(DuplicateNoticeFeed);
        var adapter = new GisTorgiPublicFeedAdapter(client);
        var batch = await adapter.FetchAsync(new SourceFetchRequest(1, null, null, null, 100), CancellationToken.None);
        var record = Assert.Single(batch.Records);
        Assert.Equal("shared-notice", record.ExternalId);
        Assert.Equal("https://torgi.gov.ru/new/public/notices/view/shared-notice", record.SourceUrl);
        var normalized = new ListingPayloadNormalizer().Normalize(record.RawJson);
        Assert.True(normalized.IsValid);
        Assert.Null(normalized.Fields!.PriceMinor);
        using var payload = System.Text.Json.JsonDocument.Parse(record.RawJson!);
        Assert.Contains("всего 2 лота", payload.RootElement.GetProperty("title").GetString()!);
        Assert.Equal(2, payload.RootElement.GetProperty("sourcePayload").GetArrayLength());
    }

    private static HttpClient CreateClient(string json) => new(new StubHandler(json));

    private const string FeedV1 = """
    {
      "generated_at": "2026-12-06T07:43:38Z",
      "lots": [
        {
          "external_id": "commercial-1",
          "source_url": "https://torgi.gov.ru/new/public/notices/view/commercial-1",
          "title": "Нежилое помещение в Москве",
          "description": "Продажа нежилого помещения",
          "category": "commercial",
          "region": "moskva",
          "region_name": "Москва",
          "municipality_name": "ЦАО",
          "transaction": "sale",
          "status": "accepting",
          "price_minor": 12500000,
          "source_updated_at": "2026-12-05T10:00:00Z",
          "assets": [
            {
              "address": "Москва, ул. Тестовая, д. 1",
              "area_m2": 125.5,
              "latitude": 55.75,
              "longitude": 37.61,
              "kind": "commercial"
            }
          ]
        },
        {
          "external_id": "parking-1",
          "source_url": "https://torgi.gov.ru/new/public/notices/view/parking-1",
          "title": "Машино-место",
          "category": "parking",
          "region": "moskovskaya-oblast",
          "region_name": "Московская область",
          "transaction": "sale",
          "status": "accepting",
          "price_minor": 5000000,
          "assets": [
            {
              "address": "Московская область, г. Химки",
              "area_m2": 18.0,
              "kind": "parking"
            }
          ]
        },
        {
          "external_id": "residential-1",
          "source_url": "https://torgi.gov.ru/new/public/notices/view/residential-1",
          "title": "Квартира",
          "category": "kvartiry",
          "region": "moskva",
          "status": "accepting",
          "assets": []
        },
        {
          "external_id": "outside-1",
          "source_url": "https://torgi.gov.ru/new/public/notices/view/outside-1",
          "title": "Коммерческий объект в другом регионе",
          "category": "commercial",
          "region": "tatarstan",
          "status": "accepting",
          "assets": []
        }
      ]
    }
    """;

    private const string DuplicateNoticeFeed = """
    {
      "generated_at":"2026-12-06T07:43:38Z",
      "lots":[
        {"external_id":"shared-notice:1","procedure_id":"shared-notice","source_url":"https://torgi.gov.ru/new/public/notices/view/shared-notice","title":"Лот 1","description":"Первое помещение","category":"commercial","region":"moskva","region_name":"Москва","transaction":"sale","status":"accepting","price_minor":10000,"assets":[{"address":"Москва, улица А"}]},
        {"external_id":"shared-notice:2","procedure_id":"shared-notice","source_url":"https://torgi.gov.ru/new/public/notices/view/shared-notice","title":"Лот 2","description":"Второе помещение","category":"commercial","region":"moskva","region_name":"Москва","transaction":"sale","status":"accepting","price_minor":20000,"assets":[{"address":"Москва, улица Б"}]}
      ]
    }
    """;

    private sealed class StubHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(GisTorgiPublicFeedAdapter.PublicFeedUrl, request.RequestUri!.ToString());
            Assert.Contains(request.Headers.UserAgent, x => x.Product?.Name == "AI-REALTY");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }
}
