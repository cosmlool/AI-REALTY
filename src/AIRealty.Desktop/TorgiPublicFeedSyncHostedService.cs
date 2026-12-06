using AIRealty.Application.Abstractions;
using AIRealty.Application.Services;
using AIRealty.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AIRealty.Desktop;

public sealed class TorgiPublicFeedSyncHostedService(
    IServiceScopeFactory scopeFactory,
    ILogger<TorgiPublicFeedSyncHostedService> logger) : BackgroundService
{
    private const string SourceCode = "gis-torgi-open-data";
    private const int DefaultPollIntervalSeconds = 21_600;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await EnsureSourceAsync(stoppingToken); }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
        catch (Exception exception)
        {
            logger.LogError(exception, "Could not register the public GIS Torgi source.");
            await DelayAsync(TimeSpan.FromMinutes(15), stoppingToken);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var retrySoon = false;
            var pollInterval = DefaultPollIntervalSeconds;
            try
            {
                var state = await GetSourceStateAsync(stoppingToken);
                pollInterval = state.PollIntervalSeconds;
                if (state.IsEnabled)
                {
                    var hasMore = true;
                    var pageNumber = 0;
                    while (hasMore && pageNumber < 100 && !stoppingToken.IsCancellationRequested)
                    {
                        using var scope = scopeFactory.CreateScope();
                        var collector = scope.ServiceProvider.GetRequiredService<IListingCollectionService>();
                        var result = await collector.CollectNextPageAsync(state.Id, stoppingToken);
                        if (result.Status is not ("Completed" or "CompletedWithWarnings"))
                        {
                            logger.LogWarning("GIS Torgi import failed. CollectionRunId={RunId}, status={Status}.",
                                result.CollectionRunId, result.Status);
                            retrySoon = true;
                            break;
                        }
                        logger.LogInformation(
                            "GIS Torgi import page completed. Received={Received}, created={Created}, updated={Updated}, unchanged={Unchanged}, rejected={Rejected}.",
                            result.ItemsReceived, result.ItemsCreated, result.ItemsUpdated,
                            result.ItemsUnchanged, result.ItemsRejected);
                        hasMore = result.HasMore;
                        pageNumber++;
                    }
                    if (hasMore)
                    {
                        logger.LogWarning("GIS Torgi import reached the per-cycle page limit; it will resume shortly.");
                        retrySoon = true;
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception)
            {
                logger.LogError(exception, "Unexpected error while refreshing the public GIS Torgi feed.");
                retrySoon = true;
            }

            await DelayAsync(retrySoon ? TimeSpan.FromMinutes(15) :
                TimeSpan.FromSeconds(Math.Clamp(pollInterval, 300, 86_400)), stoppingToken);
        }
    }

    private async Task EnsureSourceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        var source = await db.Sources.SingleOrDefaultAsync(x => x.Code == SourceCode, cancellationToken);
        if (source is not null) return;
        var now = DateTimeOffset.UtcNow;
        db.Sources.Add(new Source
        {
            Code = SourceCode,
            DisplayName = "ГИС Торги — открытая выгрузка",
            AdapterKind = "Listing",
            SourceCategory = "PublicAuctions",
            IsEnabled = true,
            PollIntervalSeconds = DefaultPollIntervalSeconds,
            CreatedUtc = now,
            UpdatedUtc = now
        });
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Registered public source {SourceCode}.", SourceCode);
    }

    private async Task<(long Id, bool IsEnabled, int PollIntervalSeconds)> GetSourceStateAsync(
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        var source = await db.Sources.SingleAsync(x => x.Code == SourceCode, cancellationToken);
        return (source.Id, source.IsEnabled, source.PollIntervalSeconds);
    }

    private static async Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        try { await Task.Delay(delay, cancellationToken); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }
}
