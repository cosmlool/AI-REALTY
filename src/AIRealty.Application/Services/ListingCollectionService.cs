using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using AIRealty.Application.Abstractions;
using AIRealty.Application.Contracts;
using AIRealty.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AIRealty.Application.Services;

public interface IListingCollectionService
{
    Task<CollectionExecutionResult> CollectNextPageAsync(long sourceId, CancellationToken cancellationToken);
}

public sealed record CollectionExecutionResult(
    long CollectionRunId,
    string Status,
    int ItemsReceived,
    int ItemsCreated,
    int ItemsUpdated,
    int ItemsUnchanged,
    int ItemsRejected,
    bool HasMore,
    string? ContinuationCursor,
    IReadOnlyList<string> Warnings);

/// <summary>Fetches and persists one page from a listing source. Scheduling remains a separate concern.</summary>
public sealed class ListingCollectionService(
    IAppDbContext db,
    ISourceAdapterCatalog catalog,
    ISourceExecutionLeaseManager leaseManager) : IListingCollectionService
{
    private static readonly ConcurrentDictionary<long, SemaphoreSlim> SourceLocks = new();

    public async Task<CollectionExecutionResult> CollectNextPageAsync(
        long sourceId,
        CancellationToken cancellationToken)
    {
        var gate = SourceLocks.GetOrAdd(sourceId, static _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, cancellationToken))
            throw new InvalidOperationException($"A collection run for source {sourceId} is already active.");

        try
        {
            await using var lease = await leaseManager.AcquireAsync(sourceId, cancellationToken);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.LostToken);
            return await CollectPageCoreAsync(sourceId, linked.Token);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<CollectionExecutionResult> CollectPageCoreAsync(
        long sourceId,
        CancellationToken cancellationToken)
    {
        var source = await db.Sources.SingleOrDefaultAsync(x => x.Id == sourceId, cancellationToken)
            ?? throw new KeyNotFoundException($"Source {sourceId} was not found.");

        var run = new CollectionRun
        {
            SourceId = source.Id,
            StartedUtc = DateTimeOffset.UtcNow,
            Status = "Running"
        };
        db.CollectionRuns.Add(run);
        source.LastAttemptUtc = run.StartedUtc;
        await db.SaveChangesAsync(cancellationToken);

        IAppDbTransaction? transaction = null;
        try
        {
            if (!source.IsEnabled)
                throw new InvalidOperationException($"Source '{source.Code}' is disabled.");
            if (!catalog.TryGetListingAdapter(source.Code, out var adapter) || adapter is null)
                throw new InvalidOperationException($"No listing adapter is registered for source '{source.Code}'.");

            var batch = await adapter.FetchAsync(
                new SourceFetchRequest(
                    source.Id,
                    source.ConfigurationJson,
                    source.Cursor,
                    source.LastSuccessUtc,
                    100),
                cancellationToken);

            ValidateBatch(batch, source.Cursor);
            transaction = await db.BeginTransactionAsync(cancellationToken);

            var created = 0;
            var updated = 0;
            var unchanged = 0;
            var rejected = 0;
            var warnings = batch.Warnings.ToList();
            var normalizer = new ListingPayloadNormalizer();

            foreach (var record in batch.Records)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var normalizedUrl = NormalizeUrl(record.SourceUrl);
                if (string.IsNullOrWhiteSpace(record.ExternalId) && normalizedUrl is null)
                {
                    rejected++;
                    continue;
                }

                var existing = !string.IsNullOrWhiteSpace(record.ExternalId)
                    ? await db.Listings.SingleOrDefaultAsync(
                        x => x.SourceId == source.Id && x.ExternalId == record.ExternalId,
                        cancellationToken)
                    : null;

                existing ??= normalizedUrl is null
                    ? null
                    : await db.Listings.SingleOrDefaultAsync(
                        x => x.SourceId == source.Id && x.NormalizedUrl == normalizedUrl,
                        cancellationToken);

                var observedUtc = record.ObservedAtUtc == default
                    ? DateTimeOffset.UtcNow
                    : record.ObservedAtUtc.ToUniversalTime();
                var hash = ComputeHash(record.RawJson, record.ExternalId, normalizedUrl);
                var normalized = normalizer.Normalize(record.RawJson);
                if (!normalized.IsValid)
                    warnings.Add($"Listing '{record.ExternalId ?? normalizedUrl}' was stored as raw data only: {string.Join("; ", normalized.Errors)}");

                if (existing is null)
                {
                    var listing = new Listing
                    {
                        SourceId = source.Id,
                        ExternalId = record.ExternalId?.Trim(),
                        SourceUrl = record.SourceUrl,
                        NormalizedUrl = normalizedUrl,
                        RawPayloadJson = record.RawJson,
                        ContentHash = hash,
                        PublishedUtc = record.PublishedAtUtc,
                        SourceUpdatedUtc = record.SourceUpdatedAtUtc,
                        FirstSeenUtc = observedUtc,
                        LastSeenUtc = observedUtc,
                        CreatedUtc = observedUtc,
                        UpdatedUtc = observedUtc
                    };
                    if (normalized.Fields is not null)
                        ApplyNormalizedFields(listing, normalized.Fields);
                    db.Listings.Add(listing);
                    await db.SaveChangesAsync(cancellationToken);
                    db.ListingSnapshots.Add(CreateSnapshot(listing, run.Id, observedUtc));
                    created++;
                }
                else
                {
                    existing.LastSeenUtc = observedUtc;
                    if (!string.Equals(existing.ContentHash, hash, StringComparison.Ordinal))
                    {
                        existing.SourceUrl = record.SourceUrl;
                        existing.RawPayloadJson = record.RawJson;
                        existing.ContentHash = hash;
                        existing.PublishedUtc = record.PublishedAtUtc ?? existing.PublishedUtc;
                        existing.SourceUpdatedUtc = record.SourceUpdatedAtUtc ?? existing.SourceUpdatedUtc;
                        existing.UpdatedUtc = observedUtc;
                        if (normalized.Fields is not null)
                            ApplyNormalizedFields(existing, normalized.Fields);
                        db.ListingSnapshots.Add(CreateSnapshot(existing, run.Id, observedUtc));
                        updated++;
                    }
                    else
                    {
                        unchanged++;
                    }
                }
            }

            run.ItemsReceived = batch.Records.Count;
            run.ItemsCreated = created;
            run.ItemsUpdated = updated;
            run.ItemsUnchanged = unchanged;
            run.ItemsRejected = rejected;
            run.ContinuationCursor = batch.NextCursor;
            run.Status = warnings.Count > 0 ? "CompletedWithWarnings" : "Completed";
            run.CompletedUtc = DateTimeOffset.UtcNow;
            source.Cursor = batch.NextCursor;
            source.LastSuccessUtc = run.CompletedUtc;
            source.UpdatedUtc = run.CompletedUtc.Value;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            await transaction.DisposeAsync();
            transaction = null;

            return new CollectionExecutionResult(
                run.Id, run.Status, run.ItemsReceived, created, updated, unchanged, rejected,
                batch.HasMore, batch.NextCursor, warnings);
        }
        catch (OperationCanceledException)
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                await transaction.DisposeAsync();
            }

            db.ClearChangeTracker();
            run = await db.CollectionRuns.SingleAsync(x => x.Id == run.Id, CancellationToken.None);
            run.Status = "Cancelled";
            run.CompletedUtc = DateTimeOffset.UtcNow;
            run.ErrorSummary = "Collection was cancelled.";
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        catch (Exception exception)
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                await transaction.DisposeAsync();
            }

            db.ClearChangeTracker();
            run = await db.CollectionRuns.SingleAsync(x => x.Id == run.Id, CancellationToken.None);
            source = await db.Sources.SingleAsync(x => x.Id == sourceId, CancellationToken.None);
            run.Status = "Failed";
            run.CompletedUtc = DateTimeOffset.UtcNow;
            run.ErrorSummary = Truncate(exception.Message, 1000);
            await db.SaveChangesAsync(CancellationToken.None);
            return new CollectionExecutionResult(
                run.Id, run.Status, run.ItemsReceived, run.ItemsCreated, run.ItemsUpdated,
                run.ItemsUnchanged, run.ItemsRejected, false, source.Cursor, Array.Empty<string>());
        }
    }


    private static void ValidateBatch(SourceFetchBatch batch, string? currentCursor)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(batch.Records);
        ArgumentNullException.ThrowIfNull(batch.Warnings);
        if (batch.Records.Count > 100)
            throw new InvalidOperationException("The listing adapter returned more than the requested page size.");
        if (batch.HasMore && string.IsNullOrWhiteSpace(batch.NextCursor))
            throw new InvalidOperationException("A listing page marked HasMore must provide a continuation cursor.");
        if (!batch.HasMore && batch.NextCursor is not null)
            throw new InvalidOperationException("A final listing page must not provide a continuation cursor.");
        if (batch.HasMore && string.Equals(batch.NextCursor, currentCursor, StringComparison.Ordinal))
            throw new InvalidOperationException("The listing continuation cursor did not advance.");
    }

    private static void ApplyNormalizedFields(Listing listing, NormalizedListingFields fields)
    {
        listing.Title = fields.Title;
        listing.Description = fields.Description;
        listing.DealType = fields.DealType;
        listing.PropertyType = fields.PropertyType;
        listing.ListingStatus = fields.ListingStatus;
        listing.PriceMinor = fields.PriceMinor;
        listing.CurrencyCode = fields.CurrencyCode;
        listing.PricePeriod = fields.PricePeriod;
        listing.AreaHundredthsSqm = fields.AreaHundredthsSqm;
        listing.Floor = fields.Floor;
        listing.FloorsTotal = fields.FloorsTotal;
        listing.AddressText = fields.AddressText;
        listing.Region = fields.Region;
        listing.City = fields.City;
        listing.District = fields.District;
        listing.LatitudeE6 = fields.LatitudeE6;
        listing.LongitudeE6 = fields.LongitudeE6;
    }

    private static ListingSnapshot CreateSnapshot(Listing listing, long runId, DateTimeOffset observedUtc) =>
        new()
        {
            ListingId = listing.Id,
            CollectionRunId = runId,
            ObservedUtc = observedUtc,
            ListingStatus = listing.ListingStatus,
            PriceMinor = listing.PriceMinor,
            CurrencyCode = listing.CurrencyCode,
            PricePeriod = listing.PricePeriod,
            AreaHundredthsSqm = listing.AreaHundredthsSqm,
            Title = listing.Title,
            Description = listing.Description,
            AddressText = listing.AddressText,
            ContentHash = listing.ContentHash,
            SnapshotJson = listing.RawPayloadJson
        };

    private static string? NormalizeUrl(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return null;

        var builder = new UriBuilder(uri)
        {
            Host = uri.Host.ToLowerInvariant(),
            Fragment = string.Empty
        };
        if ((uri.Scheme == Uri.UriSchemeHttp && uri.Port == 80) ||
            (uri.Scheme == Uri.UriSchemeHttps && uri.Port == 443))
            builder.Port = -1;

        var normalized = builder.Uri.AbsoluteUri;
        return normalized.EndsWith('/') && builder.Path != "/" ? normalized.TrimEnd('/') : normalized;
    }

    private static string ComputeHash(string? rawJson, string? externalId, string? normalizedUrl)
    {
        var payload = rawJson ?? $"{externalId?.Trim()}|{normalizedUrl}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
