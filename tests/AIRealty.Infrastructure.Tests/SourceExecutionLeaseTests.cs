using AIRealty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AIRealty.Infrastructure.Tests;

public sealed class SourceExecutionLeaseTests
{
    [Fact]
    public async Task LeaseIsExclusiveAcrossIndependentContextsAndReleasedByOwner()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AIRealty.LeaseTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var connectionString = $"Data Source={Path.Combine(directory, "lease.db")};Foreign Keys=True;Pooling=False";
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connectionString).Options;
        try
        {
            await using (var setup = new AppDbContext(options))
            {
                await setup.Database.MigrateAsync();
                setup.Sources.Add(new AIRealty.Domain.Entities.Source
                {
                    Code = "lease-test", DisplayName = "Lease test", AdapterKind = "Test",
                    SourceCategory = "Test", CreatedUtc = DateTimeOffset.UtcNow, UpdatedUtc = DateTimeOffset.UtcNow
                });
                await setup.SaveChangesAsync();
            }

            var manager = new SqliteSourceExecutionLeaseManager(new TestFactory(options));
            await using (var firstOwner = await manager.AcquireAsync(1, CancellationToken.None))
            {
                Assert.False(firstOwner.LostToken.IsCancellationRequested);
                await Assert.ThrowsAsync<InvalidOperationException>(
                    () => manager.AcquireAsync(1, CancellationToken.None));
            }

            await using var nextOwner = await manager.AcquireAsync(1, CancellationToken.None);
            Assert.False(nextOwner.LostToken.IsCancellationRequested);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class TestFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new AppDbContext(options));
        }
    }
}
