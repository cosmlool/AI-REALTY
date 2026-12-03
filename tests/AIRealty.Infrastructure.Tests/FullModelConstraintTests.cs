using AIRealty.Domain.Entities;
using AIRealty.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AIRealty.Infrastructure.Tests;

public sealed class FullModelConstraintTests
{
    [Fact]
    public async Task EnsureCreated_CreatesAllMvpTables()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);

        await db.Database.EnsureCreatedAsync();

        var expectedTables = new[]
        {
            "Sources", "Listings", "Properties", "PropertyLeads", "Contacts",
            "OwnerLeads", "PropertyContacts", "ContactEvidence", "ListingSnapshots",
            "DealRequests", "DealRequestLocations", "ContactListings", "AIAnalyses",
            "CollectionRuns", "PropertyMatchCandidates"
        };

        foreach (var table in expectedTables)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name;";
            command.Parameters.AddWithValue("$name", table);
            Assert.Equal(1L, (long)(await command.ExecuteScalarAsync())!);
        }
    }

    [Fact]
    public async Task DealRequest_RejectsInvertedBudgetAndAreaRanges()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var now = DateTimeOffset.UtcNow;
        var contact = new Contact
        {
            DisplayName = "Клиент",
            ContactType = "Person",
            CreatedUtc = now,
            UpdatedUtc = now
        };
        db.Contacts.Add(contact);
        await db.SaveChangesAsync();

        db.DealRequests.Add(new DealRequest
        {
            ContactId = contact.Id,
            Title = "Заявка с неверным диапазоном",
            DealType = "Lease",
            BudgetMinMinor = 2_000_000,
            BudgetMaxMinor = 1_000_000,
            AreaMinHundredthsSqm = 10_000,
            AreaMaxHundredthsSqm = 5_000,
            CreatedUtc = now,
            UpdatedUtc = now
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task ContactEvidence_RequiresExactlyOneTarget()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        db.ContactEvidence.Add(new ContactEvidence
        {
            EvidenceType = "UserNote",
            CapturedUtc = DateTimeOffset.UtcNow,
            VerificationStatus = "Unchecked"
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task PropertyMatchCandidate_RequiresOrderedDistinctListingIds()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var now = DateTimeOffset.UtcNow;
        var source = new Source
        {
            Code = "test-listings",
            DisplayName = "Тестовые объявления",
            AdapterKind = "Manual",
            SourceCategory = "Other",
            CreatedUtc = now,
            UpdatedUtc = now
        };
        db.Sources.Add(source);
        await db.SaveChangesAsync();

        var first = new Listing { SourceId = source.Id, FirstSeenUtc = now, LastSeenUtc = now, CreatedUtc = now, UpdatedUtc = now };
        var second = new Listing { SourceId = source.Id, FirstSeenUtc = now, LastSeenUtc = now, CreatedUtc = now, UpdatedUtc = now };
        db.Listings.AddRange(first, second);
        await db.SaveChangesAsync();

        db.PropertyMatchCandidates.Add(new PropertyMatchCandidate
        {
            ListingIdA = first.Id,
            ListingIdB = first.Id,
            Status = "Pending",
            CreatedUtc = now
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
