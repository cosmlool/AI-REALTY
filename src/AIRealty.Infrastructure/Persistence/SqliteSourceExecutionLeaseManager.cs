using System.Globalization;
using AIRealty.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace AIRealty.Infrastructure.Persistence;

public sealed class SqliteSourceExecutionLeaseManager(
    IDbContextFactory<AppDbContext> contextFactory) : ISourceExecutionLeaseManager
{
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan RenewalInterval = TimeSpan.FromMinutes(1);

    public async Task<ISourceExecutionLease> AcquireAsync(long sourceId, CancellationToken cancellationToken)
    {
        var ownerToken = Guid.NewGuid().ToString("N");
        var now = UtcText(DateTimeOffset.UtcNow);
        var expires = UtcText(DateTimeOffset.UtcNow.Add(LeaseDuration));
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var affected = await db.Database.ExecuteSqlInterpolatedAsync($@"
INSERT INTO SourceExecutionLeases (SourceId, OwnerToken, ExpiresUtc)
VALUES ({sourceId}, {ownerToken}, {expires})
ON CONFLICT(SourceId) DO UPDATE SET
    OwnerToken = excluded.OwnerToken,
    ExpiresUtc = excluded.ExpiresUtc
WHERE SourceExecutionLeases.ExpiresUtc <= {now};", cancellationToken);

        if (affected != 1)
            throw new InvalidOperationException($"Source {sourceId} is already leased by another process.");

        return new Lease(contextFactory, sourceId, ownerToken);
    }

    private static string UtcText(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private sealed class Lease(IDbContextFactory<AppDbContext> factory, long sourceId, string ownerToken)
        : ISourceExecutionLease
    {
        private readonly CancellationTokenSource _lost = new();
        private readonly Task _renewal = Task.Run(RenewAsync);
        private int _disposed;
        public CancellationToken LostToken => _lost.Token;

        private async Task RenewAsync()
        {
            using var timer = new PeriodicTimer(RenewalInterval);
            try
            {
                while (await timer.WaitForNextTickAsync(_lost.Token))
                {
                    await using var db = await factory.CreateDbContextAsync(_lost.Token);
                    var expires = UtcText(DateTimeOffset.UtcNow.Add(LeaseDuration));
                    var count = await db.Database.ExecuteSqlInterpolatedAsync(
                        $"UPDATE SourceExecutionLeases SET ExpiresUtc = {expires} WHERE SourceId = {sourceId} AND OwnerToken = {ownerToken};",
                        _lost.Token);
                    if (count != 1) { _lost.Cancel(); return; }
                }
            }
            catch (OperationCanceledException) when (_lost.IsCancellationRequested) { }
            catch { _lost.Cancel(); }
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _lost.Cancel();
            try { await _renewal.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            try
            {
                await using var db = await factory.CreateDbContextAsync();
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"DELETE FROM SourceExecutionLeases WHERE SourceId = {sourceId} AND OwnerToken = {ownerToken};");
            }
            finally { _lost.Dispose(); }
        }

        private static string UtcText(DateTimeOffset value) =>
            value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    }
}
