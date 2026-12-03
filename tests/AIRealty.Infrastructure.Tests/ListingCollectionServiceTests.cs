using AIRealty.Application.Abstractions;
using AIRealty.Application.Contracts;
using AIRealty.Application.Services;
using AIRealty.Domain.Entities;
using AIRealty.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AIRealty.Infrastructure.Tests;

public sealed class ListingCollectionServiceTests
{
    [Fact]
    public async Task CollectsPagePersistsRawListingSnapshotAndCursor()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var source = new Source
        {
            Code = "test-feed",
            DisplayName = "Test feed",
            AdapterKind = "Listing",
            SourceCategory = "Marketplace",
            CreatedUtc = DateTimeOffset.UtcNow,
            UpdatedUtc = DateTimeOffset.UtcNow
        };
        db.Sources.Add(source);
        await db.SaveChangesAsync();

        var adapter = new FakeListingAdapter();
        var catalog = new SourceAdapterCatalog([adapter]);
        var service = new ListingCollectionService(db, catalog);

        var first = await service.CollectNextPageAsync(source.Id, CancellationToken.None);

        Assert.Equal("Completed", first.Status);
        Assert.Equal(1, first.ItemsCreated);
        Assert.True(first.HasMore);
        Assert.Equal("page-2", first.ContinuationCursor);
        Assert.Equal("page-2", source.Cursor);
        Assert.Single(await db.Listings.ToListAsync());
        Assert.Single(await db.ListingSnapshots.ToListAsync());
        Assert.Equal(1, await db.CollectionRuns.CountAsync());

        adapter.Batch = new SourceFetchBatch(
            [new RawListingRecord("external-1", "https://example.test/listing/1", "{\"price\":100}", DateTimeOffset.UtcNow, null, null)],
            null, false, []);

        var second = await service.CollectNextPageAsync(source.Id, CancellationToken.None);

        Assert.Equal("Completed", second.Status);
        Assert.Equal(1, second.ItemsUnchanged);
        Assert.Equal(0, second.ItemsCreated);
        Assert.Equal(1, await db.Listings.CountAsync());
        Assert.Single(await db.ListingSnapshots.ToListAsync());
        Assert.Equal(2, await db.CollectionRuns.CountAsync());
    }

    [Fact]
    public async Task RejectsRecordsWithoutStableIdentityAndKeepsCursorOnFailure()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var source = new Source
        {
            Code = "test-feed",
            DisplayName = "Test feed",
            AdapterKind = "Listing",
            SourceCategory = "Marketplace",
            Cursor = "old-cursor",
            CreatedUtc = DateTimeOffset.UtcNow,
            UpdatedUtc = DateTimeOffset.UtcNow
        };
        db.Sources.Add(source);
        await db.SaveChangesAsync();

        var adapter = new FakeListingAdapter
        {
            Batch = new SourceFetchBatch(
                [new RawListingRecord(null, null, "{}", DateTimeOffset.UtcNow, null, null)],
                "new-cursor", false, [])
        };
        var service = new ListingCollectionService(db, new SourceAdapterCatalog([adapter]));

        var result = await service.CollectNextPageAsync(source.Id, CancellationToken.None);

        Assert.Equal("Completed", result.Status);
        Assert.Equal(1, result.ItemsRejected);
        Assert.Equal("new-cursor", source.Cursor);
        Assert.Empty(await db.Listings.ToListAsync());
    }

    [Fact]
    public async Task PersistsNormalizedFieldsFromCanonicalPayload()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var source = new Source
        {
            Code = "test-feed",
            DisplayName = "Test feed",
            AdapterKind = "Listing",
            SourceCategory = "Marketplace",
            CreatedUtc = DateTimeOffset.UtcNow,
            UpdatedUtc = DateTimeOffset.UtcNow
        };
        db.Sources.Add(source);
        await db.SaveChangesAsync();

        var adapter = new FakeListingAdapter
        {
            Batch = new SourceFetchBatch(
                [new RawListingRecord("normalized-1", "https://example.test/normalized/1",
                    """{"title":"Офис","dealType":"Lease","listingStatus":"Active","priceMinor":12500000,"currencyCode":"RUB","pricePeriod":"Month","areaHundredthsSqm":12575,"city":"Москва"}""",
                    DateTimeOffset.UtcNow, null, null)],
                null, false, [])
        };

        var result = await new ListingCollectionService(db, new SourceAdapterCatalog([adapter]))
            .CollectNextPageAsync(source.Id, CancellationToken.None);

        Assert.Equal("Completed", result.Status);
        var listing = await db.Listings.SingleAsync();
        Assert.Equal("Офис", listing.Title);
        Assert.Equal("Lease", listing.DealType);
        Assert.Equal(12_500_000, listing.PriceMinor);
        Assert.Equal("RUB", listing.CurrencyCode);
        Assert.Equal(12_575, listing.AreaHundredthsSqm);
        Assert.Equal("Москва", listing.City);
    }

    [Fact]
    public async Task AdapterFailureIsRecordedAndDoesNotAdvanceCursor()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var source = new Source
        {
            Code = "test-feed",
            DisplayName = "Test feed",
            AdapterKind = "Listing",
            SourceCategory = "Marketplace",
            Cursor = "saved-cursor",
            CreatedUtc = DateTimeOffset.UtcNow,
            UpdatedUtc = DateTimeOffset.UtcNow
        };
        db.Sources.Add(source);
        await db.SaveChangesAsync();

        var adapter = new FakeListingAdapter { ThrowOnFetch = true };
        var result = await new ListingCollectionService(db, new SourceAdapterCatalog([adapter]))
            .CollectNextPageAsync(source.Id, CancellationToken.None);

        Assert.Equal("Failed", result.Status);
        Assert.Equal("saved-cursor", source.Cursor);
        var run = await db.CollectionRuns.SingleAsync();
        Assert.Equal("Failed", run.Status);
        Assert.Contains("adapter failure", run.ErrorSummary, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class FakeListingAdapter : ISourceAdapter
    {
        public string Key => "test-feed";
        public string DisplayName => "Test feed";
        public bool ThrowOnFetch { get; set; }
        public SourceFetchBatch Batch { get; set; } = new(
            [new RawListingRecord("external-1", "https://example.test/listing/1", "{\"price\":100}", DateTimeOffset.UtcNow, null, null)],
            "page-2", true, []);

        public Task<SourceFetchBatch> FetchAsync(SourceFetchRequest request, CancellationToken cancellationToken)
        {
            if (ThrowOnFetch)
                throw new InvalidOperationException("adapter failure");
            return Task.FromResult(Batch);
        }
    }
}
