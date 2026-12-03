using AIRealty.Infrastructure;
using AIRealty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace AIRealty.Infrastructure.Tests;

public sealed class DatabaseStartupTests
{
    [Fact]
    public async Task HostStartup_AppliesDatabaseMigrationsBeforeApplicationRuns()
    {
        var dataDirectory = Path.Combine(
            Path.GetTempPath(),
            "AIRealty.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dataDirectory);
        var databasePath = Path.Combine(dataDirectory, "startup-test.db");

        var host = Host.CreateDefaultBuilder()
            .ConfigureServices(services =>
                services.AddInfrastructure($"Data Source={databasePath};Foreign Keys=True;Pooling=False"))
            .Build();

        try
        {
            await host.StartAsync();

            await using var scope = host.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            Assert.True(File.Exists(databasePath));
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.Equal(0, await db.Sources.CountAsync());
        }
        finally
        {
            await host.StopAsync();
            host.Dispose();
            if (Directory.Exists(dataDirectory))
            {
                Directory.Delete(dataDirectory, recursive: true);
            }
        }
    }
}
