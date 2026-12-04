using AIRealty.Domain.Entities;
using AIRealty.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AIRealty.Infrastructure.Tests;

public sealed class IndependentDiscoveryCursorMigrationTests
{
    [Fact]
    public async Task UpgradesExistingDatabaseAndPreservesSourceData()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:;Pooling=False");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.MigrateAsync();

        var source = new Source
        {
            Code = "legacy-source",
            DisplayName = "Legacy source",
            AdapterKind = "Listing",
            SourceCategory = "PublicWebsite",
            Cursor = "listing-cursor-before-upgrade",
            CreatedUtc = DateTimeOffset.UtcNow,
            UpdatedUtc = DateTimeOffset.UtcNow
        };
        db.Sources.Add(source);
        await db.SaveChangesAsync();
        var sourceId = source.Id;

        // Simulate a database that has not yet applied the discovery-cursor migration.
        await db.Database.MigrateAsync("20261204120000_AddSourceExecutionLeases");
        db.ChangeTracker.Clear();
        await db.Database.MigrateAsync();

        var upgraded = await db.Sources.SingleAsync(x => x.Id == sourceId);
        Assert.Equal("legacy-source", upgraded.Code);
        Assert.Equal("Legacy source", upgraded.DisplayName);
        Assert.Equal("listing-cursor-before-upgrade", upgraded.Cursor);
        Assert.Null(upgraded.PropertyDiscoveryCursor);
        Assert.Null(upgraded.OwnerDiscoveryCursor);
        Assert.Null(upgraded.PropertyDiscoveryCursorScope);
        Assert.Null(upgraded.OwnerDiscoveryCursorScope);

        upgraded.PropertyDiscoveryCursor = "property-page-2";
        upgraded.OwnerDiscoveryCursor = "owner-page-3";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var reloaded = await db.Sources.SingleAsync(x => x.Id == sourceId);
        Assert.Equal("property-page-2", reloaded.PropertyDiscoveryCursor);
        Assert.Equal("owner-page-3", reloaded.OwnerDiscoveryCursor);
    }
}
