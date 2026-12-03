using AIRealty.Domain.Entities;
using AIRealty.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AIRealty.Infrastructure.Tests;

public sealed class MigrationTests
{
    [Fact]
    public async Task InitialMigration_CreatesFullSchemaAndRecordsVersion()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);

        await db.Database.MigrateAsync();

        var pending = await db.Database.GetPendingMigrationsAsync();
        Assert.Empty(pending);

        var tableNames = await ReadTableNamesAsync(connection);
        Assert.Contains("Listings", tableNames);
        Assert.Contains("ListingSnapshots", tableNames);
        Assert.Contains("DealRequests", tableNames);
        Assert.Contains("DealRequestLocations", tableNames);
        Assert.Contains("ContactListings", tableNames);
        Assert.Contains("AIAnalyses", tableNames);
        Assert.Contains("CollectionRuns", tableNames);
        Assert.Contains("PropertyMatchCandidates", tableNames);
        Assert.Contains("__EFMigrationsHistory", tableNames);
    }

    [Fact]
    public void RuntimeModel_MatchesFrozenMigrationSnapshot()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;
        using var db = new AppDbContext(options);

        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task MigratedSchema_EnforcesOwnerLeadAndEvidenceConstraints()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.MigrateAsync();

        var now = DateTimeOffset.UtcNow;
        var source = new Source
        {
            Code = "migration-test",
            DisplayName = "Migration test",
            AdapterKind = "Manual",
            SourceCategory = "Other",
            CreatedUtc = now,
            UpdatedUtc = now
        };
        var contact = new Contact
        {
            DisplayName = "Migration test contact",
            ContactType = "Company",
            CreatedUtc = now,
            UpdatedUtc = now
        };
        db.AddRange(source, contact);
        await db.SaveChangesAsync();

        db.ContactEvidence.Add(new ContactEvidence
        {
            EvidenceType = "UserNote",
            CapturedUtc = now,
            VerificationStatus = "Unchecked"
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    private static async Task<HashSet<string>> ReadTableNamesAsync(SqliteConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table';";
        await using var reader = await command.ExecuteReaderAsync();
        var names = new HashSet<string>(StringComparer.Ordinal);
        while (await reader.ReadAsync())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }
}
