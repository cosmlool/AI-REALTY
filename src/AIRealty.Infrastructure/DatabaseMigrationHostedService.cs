using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using AIRealty.Infrastructure.Persistence;

namespace AIRealty.Infrastructure;

public sealed class DatabaseMigrationHostedService(
    IServiceScopeFactory scopeFactory,
    ILogger<DatabaseMigrationHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var pendingMigrations = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToArray();

        if (pendingMigrations.Length == 0)
        {
            logger.LogInformation("SQLite database is up to date.");
            return;
        }

        await CreateBackupIfDatabaseExistsAsync(db, cancellationToken);
        logger.LogInformation("Applying {MigrationCount} database migration(s).", pendingMigrations.Length);
        await db.Database.MigrateAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static async Task CreateBackupIfDatabaseExistsAsync(
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        var connectionString = db.Database.GetConnectionString();
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        var builder = new SqliteConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(builder.DataSource) ||
            builder.DataSource == ":memory:" ||
            !File.Exists(builder.DataSource) ||
            new FileInfo(builder.DataSource).Length == 0)
        {
            return;
        }

        var fullDatabasePath = Path.GetFullPath(builder.DataSource);
        var backupDirectory = Path.Combine(Path.GetDirectoryName(fullDatabasePath)!, "backups");
        Directory.CreateDirectory(backupDirectory);
        var backupPath = Path.Combine(
            backupDirectory,
            $"ai-realty-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}.db");

        await using var source = new SqliteConnection(connectionString);
        await source.OpenAsync(cancellationToken);
        await using var destination = new SqliteConnection($"Data Source={backupPath}");
        await destination.OpenAsync(cancellationToken);
        source.BackupDatabase(destination);
    }
}
