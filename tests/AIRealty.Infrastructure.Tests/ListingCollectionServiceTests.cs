using AIRealty.Application.Abstractions;
using AIRealty.Application.Contracts;
using AIRealty.Application.Services;
using AIRealty.Domain.Entities;
using AIRealty.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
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
        var service = new ListingCollectionService(db, catalog, NoopSourceExecutionLeaseManager.Instance);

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
        var service = new ListingCollectionService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance);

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

        var result = await new ListingCollectionService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance)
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
        var result = await new ListingCollectionService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance)
            .CollectNextPageAsync(source.Id, CancellationToken.None);

        Assert.Equal("Failed", result.Status);
        Assert.Equal("saved-cursor", source.Cursor);
        var run = await db.CollectionRuns.SingleAsync();
        Assert.Equal("Failed", run.Status);
        Assert.Contains("adapter failure", run.ErrorSummary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DuplicateExternalIdsInOneBatchUpdateSingleListing()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var source = CreateSource();
        db.Sources.Add(source);
        await db.SaveChangesAsync();

        var adapter = new FakeListingAdapter
        {
            Batch = new SourceFetchBatch(
            [
                new RawListingRecord("duplicate-1", "https://example.test/a", """{"title":"Первая версия"}""", DateTimeOffset.UtcNow, null, null),
                new RawListingRecord("duplicate-1", "https://example.test/a", """{"title":"Вторая версия"}""", DateTimeOffset.UtcNow, null, null)
            ], "next", false, [])
        };

        var result = await new ListingCollectionService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance)
            .CollectNextPageAsync(source.Id, CancellationToken.None);

        Assert.Equal(1, result.ItemsCreated);
        Assert.Equal(1, result.ItemsUpdated);
        Assert.Equal(1, await db.Listings.CountAsync());
        Assert.Equal(2, await db.ListingSnapshots.CountAsync());
        Assert.Contains("Вторая версия", (await db.Listings.SingleAsync()).RawPayloadJson);
    }

    [Fact]
    public async Task CancellationIsRecordedAndDoesNotAdvanceCursor()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var source = CreateSource();
        source.Cursor = "saved-cursor";
        db.Sources.Add(source);
        await db.SaveChangesAsync();

        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var adapter = new FakeListingAdapter
        {
            FetchHandler = async (_, token) =>
            {
                entered.TrySetResult(true);
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return new SourceFetchBatch([], "new-cursor", false, []);
            }
        };
        var service = new ListingCollectionService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance);
        using var cts = new CancellationTokenSource();
        var collection = service.CollectNextPageAsync(source.Id, cts.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => collection);

        Assert.Equal("saved-cursor", source.Cursor);
        var run = await db.CollectionRuns.SingleAsync();
        Assert.Equal("Cancelled", run.Status);
        Assert.Empty(await db.Listings.ToListAsync());
    }

    [Fact]
    public async Task RejectsConcurrentRunForSameSource()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var source = CreateSource();
        db.Sources.Add(source);
        await db.SaveChangesAsync();

        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var adapter = new FakeListingAdapter
        {
            FetchHandler = async (_, _) =>
            {
                entered.TrySetResult(true);
                await release.Task.WaitAsync(TimeSpan.FromSeconds(5));
                return new SourceFetchBatch([], null, false, []);
            }
        };
        var service = new ListingCollectionService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance);

        var firstRun = service.CollectNextPageAsync(source.Id, CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CollectNextPageAsync(source.Id, CancellationToken.None));
        release.TrySetResult(true);
        var result = await firstRun;

        Assert.Equal("Completed", result.Status);
        Assert.Equal(1, await db.CollectionRuns.CountAsync());
    }


    [Fact]
    public async Task RollsBackEntireListingPageWhenSnapshotPersistenceFails()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var interceptor = new FailOnSaveChangesInterceptor();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(interceptor)
            .Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var source = CreateSource();
        source.Cursor = "saved-cursor";
        db.Sources.Add(source);
        await db.SaveChangesAsync();

        interceptor.Arm(failOnSaveNumber: 3);
        var adapter = new FakeListingAdapter
        {
            Batch = new SourceFetchBatch(
                [new RawListingRecord("atomic-1", "https://example.test/atomic/1",
                    """{"title":"Тестовый объект"}""", DateTimeOffset.UtcNow, null, null)],
                "next-cursor", true, [])
        };
        var service = new ListingCollectionService(
            db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance);

        var result = await service.CollectNextPageAsync(source.Id, CancellationToken.None);

        Assert.Equal("Failed", result.Status);
        Assert.Empty(await db.Listings.ToListAsync());
        Assert.Empty(await db.ListingSnapshots.ToListAsync());
        var savedSource = await db.Sources.SingleAsync();
        Assert.Equal("saved-cursor", savedSource.Cursor);
        Assert.Null(savedSource.LastSuccessUtc);
        var run = await db.CollectionRuns.SingleAsync();
        Assert.Equal("Failed", run.Status);
        Assert.Contains("Injected failure", run.ErrorSummary);
    }

    private sealed class FailOnSaveChangesInterceptor : SaveChangesInterceptor
    {
        private int _saveCount;
        private int? _failOnSaveNumber;

        public void Arm(int failOnSaveNumber)
        {
            _saveCount = 0;
            _failOnSaveNumber = failOnSaveNumber;
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            var current = Interlocked.Increment(ref _saveCount);
            if (_failOnSaveNumber == current)
            {
                _failOnSaveNumber = null;
                throw new InvalidOperationException("Injected failure during snapshot persistence.");
            }

            return ValueTask.FromResult(result);
        }
    }

    private static Source CreateSource() => new()
    {
        Code = "test-feed",
        DisplayName = "Test feed",
        AdapterKind = "Listing",
        SourceCategory = "Marketplace",
        CreatedUtc = DateTimeOffset.UtcNow,
        UpdatedUtc = DateTimeOffset.UtcNow
    };

    private sealed class FakeListingAdapter : ISourceAdapter
    {
        public string Key => "test-feed";
        public string DisplayName => "Test feed";
        public bool ThrowOnFetch { get; set; }
        public Func<SourceFetchRequest, CancellationToken, Task<SourceFetchBatch>>? FetchHandler { get; set; }
        public SourceFetchBatch Batch { get; set; } = new(
            [new RawListingRecord("external-1", "https://example.test/listing/1", "{\"price\":100}", DateTimeOffset.UtcNow, null, null)],
            "page-2", true, []);

        public Task<SourceFetchBatch> FetchAsync(SourceFetchRequest request, CancellationToken cancellationToken)
        {
            if (ThrowOnFetch)
                throw new InvalidOperationException("adapter failure");
            return FetchHandler is null ? Task.FromResult(Batch) : FetchHandler(request, cancellationToken);
        }
    }
}
