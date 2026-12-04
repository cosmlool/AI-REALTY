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

public sealed class PropertyDiscoveryServiceTests
{
    [Fact]
    public async Task PersistsPropertyLeadWithoutPromotingItToVerifiedProperty()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var source = new Source
        {
            Code = "property-feed", DisplayName = "Property feed", AdapterKind = "PropertyDiscovery",
            SourceCategory = "MapCatalog", CreatedUtc = DateTimeOffset.UtcNow, UpdatedUtc = DateTimeOffset.UtcNow
        };
        db.Sources.Add(source);
        await db.SaveChangesAsync();

        var adapter = new FakePropertyAdapter();
        var service = new PropertyDiscoveryService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance);
        var result = await service.DiscoverAsync(source.Id, "офис", CancellationToken.None);

        Assert.Equal("Completed", result.Status);
        Assert.Equal(1, result.ItemsCreated);
        var lead = await db.PropertyLeads.SingleAsync();
        Assert.Equal("New", lead.DiscoveryStatus);
        Assert.Null(lead.PromotedPropertyId);
        Assert.Equal("Москва", lead.City);
        Assert.Empty(await db.Properties.ToListAsync());
        Assert.Equal(1, await db.CollectionRuns.CountAsync());
    }

    [Fact]
    public async Task RepeatedExternalIdUpdatesExistingLeadInsteadOfDuplicating()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var source = new Source
        {
            Code = "property-feed", DisplayName = "Property feed", AdapterKind = "PropertyDiscovery",
            SourceCategory = "MapCatalog", CreatedUtc = DateTimeOffset.UtcNow, UpdatedUtc = DateTimeOffset.UtcNow
        };
        db.Sources.Add(source);
        await db.SaveChangesAsync();

        var adapter = new FakePropertyAdapter();
        var service = new PropertyDiscoveryService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance);
        await service.DiscoverAsync(source.Id, null, CancellationToken.None);
        adapter.Record = adapter.Record with { RawJson = """{"version":2}""", DisplayName = "Бизнес-центр 2" };
        var result = await service.DiscoverAsync(source.Id, null, CancellationToken.None);

        Assert.Equal(1, result.ItemsUpdated);
        Assert.Equal(1, await db.PropertyLeads.CountAsync());
        Assert.Equal("Бизнес-центр 2", (await db.PropertyLeads.SingleAsync()).DisplayName);
    }

    [Fact]
    public async Task AdvancesCursorOnlyAfterEachPageIsCommittedAndClearsItOnFinalPage()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var source = new Source
        {
            Code = "property-feed", DisplayName = "Property feed", AdapterKind = "PropertyDiscovery",
            SourceCategory = "MapCatalog", CreatedUtc = DateTimeOffset.UtcNow, UpdatedUtc = DateTimeOffset.UtcNow
        };
        db.Sources.Add(source);
        await db.SaveChangesAsync();

        var adapter = new FakePropertyAdapter();
        adapter.Pages.Enqueue(new DiscoveryPage<PropertyDiscoveryRecord>([adapter.Record], "page-2", true, []));
        adapter.Pages.Enqueue(new DiscoveryPage<PropertyDiscoveryRecord>(
            [adapter.Record with { ExternalRecordId = "object-2", SourceUrl = "https://example.test/property/2" }], null, false, []));
        var service = new PropertyDiscoveryService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance);

        var first = await service.DiscoverAsync(source.Id, "офис", CancellationToken.None);
        Assert.True(first.HasMore);
        Assert.Equal("page-2", first.NextCursor);
        Assert.Equal("page-2", (await db.Sources.SingleAsync()).PropertyDiscoveryCursor);

        var second = await service.DiscoverAsync(source.Id, "офис", CancellationToken.None);
        Assert.False(second.HasMore);
        Assert.Null(second.NextCursor);
        Assert.Null((await db.Sources.SingleAsync()).PropertyDiscoveryCursor);
        Assert.Equal(new string?[] { null, "page-2" }, adapter.RequestCursors);
        Assert.Equal(2, await db.PropertyLeads.CountAsync());
    }

    [Fact]
    public async Task RollsBackPropertyPageAndCursorWhenPageSaveFails()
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
        var source = new Source
        {
            Code = "property-feed", DisplayName = "Property feed", AdapterKind = "PropertyDiscovery",
            SourceCategory = "MapCatalog", CreatedUtc = DateTimeOffset.UtcNow, UpdatedUtc = DateTimeOffset.UtcNow
        };
        db.Sources.Add(source);
        await db.SaveChangesAsync();
        interceptor.Arm(2);
        var adapter = new FakePropertyAdapter();
        adapter.Pages.Enqueue(new DiscoveryPage<PropertyDiscoveryRecord>([adapter.Record], "retry-page", true, []));
        var service = new PropertyDiscoveryService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance);

        var result = await service.DiscoverAsync(source.Id, null, CancellationToken.None);

        Assert.Equal("Failed", result.Status);
        Assert.Empty(await db.PropertyLeads.ToListAsync());
        Assert.Null((await db.Sources.SingleAsync()).PropertyDiscoveryCursor);
        Assert.Null((await db.Sources.SingleAsync()).PropertyDiscoveryCursorScope);
    }


    [Fact]
    public async Task ResetsPropertyCursorWhenSearchScopeChanges()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var source = new Source { Code = "property-feed", DisplayName = "Property feed", AdapterKind = "PropertyDiscovery", SourceCategory = "MapCatalog", CreatedUtc = DateTimeOffset.UtcNow, UpdatedUtc = DateTimeOffset.UtcNow };
        db.Sources.Add(source);
        await db.SaveChangesAsync();
        var adapter = new FakePropertyAdapter();
        adapter.Pages.Enqueue(new DiscoveryPage<PropertyDiscoveryRecord>([adapter.Record], "office-page-2", true, []));
        adapter.Pages.Enqueue(new DiscoveryPage<PropertyDiscoveryRecord>([], null, false, []));
        var service = new PropertyDiscoveryService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance);
        await service.DiscoverAsync(source.Id, "офис", CancellationToken.None);
        var previousScope = (await db.Sources.SingleAsync()).PropertyDiscoveryCursorScope;
        var result = await service.DiscoverAsync(source.Id, "склад", CancellationToken.None);
        Assert.Equal("Completed", result.Status);
        Assert.Equal(new string?[] { null, null }, adapter.RequestCursors);
        var updatedSource = await db.Sources.SingleAsync();
        Assert.Null(updatedSource.PropertyDiscoveryCursor);
        Assert.NotEqual(previousScope, updatedSource.PropertyDiscoveryCursorScope);
    }

    [Fact]
    public async Task RejectsRepeatedPropertyCursorWithoutAdvancingSavedCursor()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var source = new Source { Code = "property-feed", DisplayName = "Property feed", AdapterKind = "PropertyDiscovery", SourceCategory = "MapCatalog", CreatedUtc = DateTimeOffset.UtcNow, UpdatedUtc = DateTimeOffset.UtcNow };
        db.Sources.Add(source);
        await db.SaveChangesAsync();
        var adapter = new FakePropertyAdapter();
        adapter.Pages.Enqueue(new DiscoveryPage<PropertyDiscoveryRecord>([adapter.Record], "stuck-cursor", true, []));
        adapter.Pages.Enqueue(new DiscoveryPage<PropertyDiscoveryRecord>([adapter.Record with { ExternalRecordId = "object-2", SourceUrl = "https://example.test/property/2" }], "stuck-cursor", true, []));
        var service = new PropertyDiscoveryService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance);
        var first = await service.DiscoverAsync(source.Id, "офис", CancellationToken.None);
        var second = await service.DiscoverAsync(source.Id, "офис", CancellationToken.None);
        Assert.Equal("Completed", first.Status);
        Assert.Equal("Failed", second.Status);
        Assert.Equal(new string?[] { null, "stuck-cursor" }, adapter.RequestCursors);
        Assert.Equal("stuck-cursor", (await db.Sources.SingleAsync()).PropertyDiscoveryCursor);
        Assert.Single(await db.PropertyLeads.ToListAsync());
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
                throw new InvalidOperationException("Injected page persistence failure.");
            }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class FakePropertyAdapter : IPropertyDiscoveryAdapter
    {
        public string Key => "property-feed";
        public string DisplayName => "Property feed";
        public Queue<DiscoveryPage<PropertyDiscoveryRecord>> Pages { get; } = new();
        public List<string?> RequestCursors { get; } = [];
        public PropertyDiscoveryRecord Record { get; set; } = new(
            "object-1", "https://example.test/property/1", "Бизнес-центр", "Office",
            "Москва, Тверская, 1", "Москва", "Москва", "ЦАО", 55_750_000, 37_610_000,
            12_500, """{"version":1}""", DateTimeOffset.UtcNow);

        public Task<DiscoveryPage<PropertyDiscoveryRecord>> DiscoverAsync(
            PropertyDiscoveryRequest request, CancellationToken cancellationToken)
        {
            RequestCursors.Add(request.ContinuationCursor);
            var page = Pages.Count > 0 ? Pages.Dequeue() : new DiscoveryPage<PropertyDiscoveryRecord>([Record], null, false, []);
            return Task.FromResult(page);
        }
    }
}
