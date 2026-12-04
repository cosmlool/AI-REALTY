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

public sealed class OwnerDiscoveryServiceTests
{
    [Fact]
    public async Task PersistsUnverifiedOwnerLeadAndUncheckedEvidence()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var source = await AddSourceAsync(db);
        var adapter = new FakeOwnerAdapter();
        var service = new OwnerDiscoveryService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance);

        var result = await service.DiscoverAsync(source.Id, "арендодатель", "Москва, Тверская, 1", CancellationToken.None);

        Assert.Equal("Completed", result.Status);
        Assert.Equal(1, result.ItemsCreated);
        var lead = await db.OwnerLeads.SingleAsync();
        var contact = await db.Contacts.SingleAsync();
        var evidence = await db.ContactEvidence.SingleAsync();
        Assert.Equal(contact.Id, lead.ContactId);
        Assert.Equal("Управляющая компания", lead.ClaimedRole);
        Assert.Equal("Unverified", lead.VerificationStatus);
        Assert.Equal("Unchecked", evidence.VerificationStatus);
        Assert.Equal(source.Id, evidence.SourceId);
        Assert.Equal("https://example.test/contacts/1", evidence.EvidenceUrl);
        Assert.Equal("owner-1", evidence.ExternalRecordId);
    }

    [Fact]
    public async Task RepeatedSourceUrlUpdatesExistingLeadAndEvidence()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var source = await AddSourceAsync(db);
        var adapter = new FakeOwnerAdapter();
        var service = new OwnerDiscoveryService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance);

        await service.DiscoverAsync(source.Id, null, null, CancellationToken.None);
        adapter.Records = [adapter.Records[0] with
        {
            DisplayName = "Новое название",
            ClaimedRole = "Брокер",
            EvidenceExcerpt = "Обновлённое описание"
        }];
        var result = await service.DiscoverAsync(source.Id, null, null, CancellationToken.None);

        Assert.Equal(1, result.ItemsUpdated);
        Assert.Equal(1, await db.Contacts.CountAsync());
        Assert.Equal(1, await db.OwnerLeads.CountAsync());
        Assert.Equal(1, await db.ContactEvidence.CountAsync());
        Assert.Equal("Новое название", (await db.Contacts.SingleAsync()).DisplayName);
        Assert.Equal("Брокер", (await db.OwnerLeads.SingleAsync()).ClaimedRole);
        Assert.Equal("Unverified", (await db.OwnerLeads.SingleAsync()).VerificationStatus);
    }

    [Fact]
    public async Task PersistsAndDeduplicatesRecordsThatOnlyHaveExternalIds()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var source = await AddSourceAsync(db);
        var adapter = new FakeOwnerAdapter
        {
            Records = [new OwnerDiscoveryRecord(
                "registry-contact-42", null, "ООО Владелец", "ООО Владелец",
                null, null, "Организация", "Карточка организации", null, DateTimeOffset.UtcNow)]
        };
        var service = new OwnerDiscoveryService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance);

        var first = await service.DiscoverAsync(source.Id, null, null, CancellationToken.None);
        var second = await service.DiscoverAsync(source.Id, null, null, CancellationToken.None);

        Assert.Equal(1, first.ItemsCreated);
        Assert.Equal(1, second.ItemsUnchanged);
        Assert.Equal(1, await db.OwnerLeads.CountAsync());
        var evidence = await db.ContactEvidence.SingleAsync();
        Assert.Equal("registry-contact-42", evidence.ExternalRecordId);
        Assert.Null(evidence.EvidenceUrl);
    }

    [Fact]
    public async Task DoesNotMergeDifferentRecordsByDisplayNameAndRejectsMissingStableIdentity()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var source = await AddSourceAsync(db);
        var adapter = new FakeOwnerAdapter();
        var sameName = adapter.Records[0] with
        {
            ExternalRecordId = "owner-2",
            SourceUrl = "https://example.test/contacts/2"
        };
        var noEvidence = adapter.Records[0] with
        {
            ExternalRecordId = null,
            SourceUrl = "javascript:alert(1)"
        };
        adapter.Records = [adapter.Records[0], sameName, noEvidence];
        var service = new OwnerDiscoveryService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance);

        var result = await service.DiscoverAsync(source.Id, null, null, CancellationToken.None);

        Assert.Equal(2, result.ItemsCreated);
        Assert.Equal(1, result.ItemsRejected);
        Assert.Equal(2, await db.Contacts.CountAsync());
        Assert.Equal(2, await db.OwnerLeads.CountAsync());
        Assert.Equal(2, await db.ContactEvidence.CountAsync());
    }


    [Fact]
    public async Task RollsBackContactAndOwnerLeadWhenEvidenceSaveFails()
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
        var source = await AddSourceAsync(db);
        interceptor.Arm(failOnSaveNumber: 4);
        var adapter = new FakeOwnerAdapter();
        adapter.Pages.Enqueue(new DiscoveryPage<OwnerDiscoveryRecord>(adapter.Records, "retry-this-page", true, []));
        var service = new OwnerDiscoveryService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance);

        var result = await service.DiscoverAsync(source.Id, null, null, CancellationToken.None);

        Assert.Equal("Failed", result.Status);
        Assert.Equal(0, await db.Contacts.CountAsync());
        Assert.Equal(0, await db.OwnerLeads.CountAsync());
        Assert.Equal(0, await db.ContactEvidence.CountAsync());
        var run = await db.CollectionRuns.SingleAsync();
        Assert.Equal("Failed", run.Status);
        Assert.Contains("Injected failure", run.ErrorSummary);
        Assert.Null((await db.Sources.SingleAsync()).LastSuccessUtc);
        Assert.Null((await db.Sources.SingleAsync()).OwnerDiscoveryCursor);
    }

    [Fact]
    public async Task AdvancesOwnerCursorAcrossPagesAndClearsItAfterLastPage()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var source = await AddSourceAsync(db);
        var adapter = new FakeOwnerAdapter();
        var firstRecord = adapter.Records[0];
        adapter.Pages.Enqueue(new DiscoveryPage<OwnerDiscoveryRecord>([firstRecord], "owners-page-2", true, []));
        adapter.Pages.Enqueue(new DiscoveryPage<OwnerDiscoveryRecord>(
            [firstRecord with { ExternalRecordId = "owner-2", SourceUrl = "https://example.test/contacts/2" }], null, false, []));
        var service = new OwnerDiscoveryService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance);

        var first = await service.DiscoverAsync(source.Id, null, null, CancellationToken.None);
        Assert.True(first.HasMore);
        Assert.Equal("owners-page-2", first.NextCursor);
        Assert.Equal("owners-page-2", (await db.Sources.SingleAsync()).OwnerDiscoveryCursor);

        var second = await service.DiscoverAsync(source.Id, null, null, CancellationToken.None);
        Assert.False(second.HasMore);
        Assert.Null(second.NextCursor);
        Assert.Null((await db.Sources.SingleAsync()).OwnerDiscoveryCursor);
        Assert.Equal(new string?[] { null, "owners-page-2" }, adapter.RequestCursors);
        Assert.Equal(2, await db.OwnerLeads.CountAsync());
    }


    [Fact]
    public async Task ResetsOwnerCursorWhenSearchScopeChanges()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var source = await AddSourceAsync(db);
        var adapter = new FakeOwnerAdapter();
        adapter.Pages.Enqueue(new DiscoveryPage<OwnerDiscoveryRecord>(adapter.Records, "owner-office-page-2", true, []));
        adapter.Pages.Enqueue(new DiscoveryPage<OwnerDiscoveryRecord>([], null, false, []));
        var service = new OwnerDiscoveryService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance);
        await service.DiscoverAsync(source.Id, "арендодатель", "Москва", CancellationToken.None);
        var previousScope = (await db.Sources.SingleAsync()).OwnerDiscoveryCursorScope;
        var result = await service.DiscoverAsync(source.Id, "собственник", "Москва", CancellationToken.None);
        Assert.Equal("Completed", result.Status);
        Assert.Equal(new string?[] { null, null }, adapter.RequestCursors);
        var updatedSource = await db.Sources.SingleAsync();
        Assert.Null(updatedSource.OwnerDiscoveryCursor);
        Assert.NotEqual(previousScope, updatedSource.OwnerDiscoveryCursorScope);
    }

    [Fact]
    public async Task RejectsRepeatedOwnerCursorWithoutAdvancingSavedCursor()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var source = await AddSourceAsync(db);
        var adapter = new FakeOwnerAdapter();
        adapter.Pages.Enqueue(new DiscoveryPage<OwnerDiscoveryRecord>(adapter.Records, "stuck-owner-cursor", true, []));
        adapter.Pages.Enqueue(new DiscoveryPage<OwnerDiscoveryRecord>([], "stuck-owner-cursor", true, []));
        var service = new OwnerDiscoveryService(db, new SourceAdapterCatalog([adapter]), NoopSourceExecutionLeaseManager.Instance);
        var first = await service.DiscoverAsync(source.Id, "арендодатель", "Москва", CancellationToken.None);
        var second = await service.DiscoverAsync(source.Id, "арендодатель", "Москва", CancellationToken.None);
        Assert.Equal("Completed", first.Status);
        Assert.Equal("Failed", second.Status);
        Assert.Equal(new string?[] { null, "stuck-owner-cursor" }, adapter.RequestCursors);
        Assert.Equal("stuck-owner-cursor", (await db.Sources.SingleAsync()).OwnerDiscoveryCursor);
        Assert.Single(await db.OwnerLeads.ToListAsync());
    }

    private static async Task<Source> AddSourceAsync(AppDbContext db)
    {
        var source = new Source
        {
            Code = "owner-feed",
            DisplayName = "Owner feed",
            AdapterKind = "OwnerDiscovery",
            SourceCategory = "CorporateWebsite",
            CreatedUtc = DateTimeOffset.UtcNow,
            UpdatedUtc = DateTimeOffset.UtcNow
        };
        db.Sources.Add(source);
        await db.SaveChangesAsync();
        return source;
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
                throw new InvalidOperationException("Injected failure during evidence persistence.");
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class FakeOwnerAdapter : IOwnerDiscoveryAdapter
    {
        public Queue<DiscoveryPage<OwnerDiscoveryRecord>> Pages { get; } = new();
        public List<string?> RequestCursors { get; } = [];
        public string Key => "owner-feed";
        public string DisplayName => "Owner feed";
        public IReadOnlyList<OwnerDiscoveryRecord> Records { get; set; } =
        [
            new("owner-1", "https://example.test/contacts/1", "ООО Пример",
                "ООО Пример", "+7 (495) 123-45-67", "INFO@EXAMPLE.TEST",
                "Управляющая компания", "Контакты управляющей компании",
                "Указан телефон отдела аренды.", DateTimeOffset.UtcNow)
        ];

        public Task<DiscoveryPage<OwnerDiscoveryRecord>> DiscoverAsync(
            OwnerDiscoveryRequest request, CancellationToken cancellationToken)
        {
            RequestCursors.Add(request.ContinuationCursor);
            var page = Pages.Count > 0 ? Pages.Dequeue() : new DiscoveryPage<OwnerDiscoveryRecord>(Records, null, false, []);
            return Task.FromResult(page);
        }
    }
}
