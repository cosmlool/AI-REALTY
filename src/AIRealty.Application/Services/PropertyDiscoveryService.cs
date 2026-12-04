using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using AIRealty.Application.Abstractions;
using AIRealty.Application.Contracts;
using AIRealty.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AIRealty.Application.Services;

public interface IPropertyDiscoveryService
{
    Task<DiscoveryExecutionResult> DiscoverAsync(long sourceId, string? searchText, CancellationToken cancellationToken);
}

public sealed record DiscoveryExecutionResult(
    long CollectionRunId,
    string Status,
    int ItemsReceived,
    int ItemsCreated,
    int ItemsUpdated,
    int ItemsUnchanged,
    int ItemsRejected,
    IReadOnlyList<string> Warnings)
{
    public bool HasMore { get; init; }
    public string? NextCursor { get; init; }
}

/// <summary>Persists discovered physical-property candidates without promoting them to verified Property records.</summary>
public sealed class PropertyDiscoveryService(
    IAppDbContext db,
    ISourceAdapterCatalog catalog,
    ISourceExecutionLeaseManager leaseManager) : IPropertyDiscoveryService
{
    private static readonly ConcurrentDictionary<long, SemaphoreSlim> SourceLocks = new();

    public async Task<DiscoveryExecutionResult> DiscoverAsync(
        long sourceId,
        string? searchText,
        CancellationToken cancellationToken)
    {
        var gate = SourceLocks.GetOrAdd(sourceId, static _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, cancellationToken))
            throw new InvalidOperationException($"A discovery run for source {sourceId} is already active.");

        try
        {
            await using var lease = await leaseManager.AcquireAsync(sourceId, cancellationToken);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.LostToken);
            return await DiscoverCoreAsync(sourceId, searchText, linked.Token);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<DiscoveryExecutionResult> DiscoverCoreAsync(
        long sourceId,
        string? searchText,
        CancellationToken cancellationToken)
    {
        var source = await db.Sources.SingleOrDefaultAsync(x => x.Id == sourceId, cancellationToken)
            ?? throw new KeyNotFoundException($"Source {sourceId} was not found.");
        var run = new CollectionRun { SourceId = source.Id, StartedUtc = DateTimeOffset.UtcNow };
        db.CollectionRuns.Add(run);
        source.LastAttemptUtc = run.StartedUtc;
        await db.SaveChangesAsync(cancellationToken);

        IAppDbTransaction? transaction = null;
        try
        {
            if (!source.IsEnabled)
                throw new InvalidOperationException($"Source '{source.Code}' is disabled.");
            if (!catalog.TryGetPropertyDiscoveryAdapter(source.Code, out var adapter) || adapter is null)
                throw new InvalidOperationException($"No property discovery adapter is registered for source '{source.Code}'.");

            var cursorScope = HashScope(searchText);
            var requestCursor = source.PropertyDiscoveryCursorScope == cursorScope
                ? source.PropertyDiscoveryCursor : null;
            var page = await adapter.DiscoverAsync(
                new PropertyDiscoveryRequest(source.Id, source.ConfigurationJson, requestCursor, searchText, 100),
                cancellationToken);
            ValidatePage(page, requestCursor);
            var records = page.Records;
            if (records.Count > 100)
                throw new InvalidOperationException("The property discovery adapter returned more than the requested page size.");

            transaction = await db.BeginTransactionAsync(cancellationToken);

            var created = 0;
            var updated = 0;
            var unchanged = 0;
            var rejected = 0;
            var warnings = new List<string>();

            foreach (var record in records)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var externalId = string.IsNullOrWhiteSpace(record.ExternalRecordId)
                    ? null : record.ExternalRecordId.Trim();
                var sourceUrl = NormalizeUrl(record.SourceUrl);
                if (externalId is null && sourceUrl is null)
                {
                    rejected++;
                    continue;
                }

                var existing = externalId is null ? null : await db.PropertyLeads.SingleOrDefaultAsync(
                    x => x.SourceId == source.Id && x.ExternalRecordId == externalId, cancellationToken);
                existing ??= sourceUrl is null ? null : await db.PropertyLeads.SingleOrDefaultAsync(
                    x => x.SourceId == source.Id && x.SourceUrl == sourceUrl, cancellationToken);

                var observed = record.ObservedAtUtc == default
                    ? DateTimeOffset.UtcNow : record.ObservedAtUtc.ToUniversalTime();
                var hash = Hash(record.RawJson, externalId, sourceUrl);

                if (record.ApproxAreaHundredthsSqm is < 0 ||
                    record.LatitudeE6 is < -90_000_000 or > 90_000_000 ||
                    record.LongitudeE6 is < -180_000_000 or > 180_000_000)
                {
                    rejected++;
                    warnings.Add($"Discovery record '{externalId ?? sourceUrl}' has invalid area or coordinates.");
                    continue;
                }

                if (existing is null)
                {
                    db.PropertyLeads.Add(new PropertyLead
                    {
                        SourceId = source.Id,
                        ExternalRecordId = externalId,
                        SourceUrl = sourceUrl,
                        DisplayName = Clean(record.DisplayName),
                        PropertyType = Clean(record.PropertyType),
                        AddressText = Clean(record.AddressText),
                        Region = Clean(record.Region),
                        City = Clean(record.City),
                        District = Clean(record.District),
                        LatitudeE6 = record.LatitudeE6,
                        LongitudeE6 = record.LongitudeE6,
                        ApproxAreaHundredthsSqm = record.ApproxAreaHundredthsSqm,
                        DiscoveryStatus = "New",
                        RawPayloadJson = record.RawJson,
                        ContentHash = hash,
                        FirstSeenUtc = observed,
                        LastSeenUtc = observed,
                        CreatedUtc = observed,
                        UpdatedUtc = observed
                    });
                    created++;
                }
                else
                {
                    existing.LastSeenUtc = observed;
                    if (!string.Equals(existing.ContentHash, hash, StringComparison.Ordinal))
                    {
                        existing.SourceUrl = sourceUrl ?? existing.SourceUrl;
                        existing.DisplayName = Clean(record.DisplayName) ?? existing.DisplayName;
                        existing.PropertyType = Clean(record.PropertyType) ?? existing.PropertyType;
                        existing.AddressText = Clean(record.AddressText) ?? existing.AddressText;
                        existing.Region = Clean(record.Region) ?? existing.Region;
                        existing.City = Clean(record.City) ?? existing.City;
                        existing.District = Clean(record.District) ?? existing.District;
                        existing.LatitudeE6 = record.LatitudeE6 ?? existing.LatitudeE6;
                        existing.LongitudeE6 = record.LongitudeE6 ?? existing.LongitudeE6;
                        existing.ApproxAreaHundredthsSqm = record.ApproxAreaHundredthsSqm ?? existing.ApproxAreaHundredthsSqm;
                        existing.RawPayloadJson = record.RawJson;
                        existing.ContentHash = hash;
                        existing.UpdatedUtc = observed;
                        updated++;
                    }
                    else
                    {
                        unchanged++;
                    }
                }
            }

            source.PropertyDiscoveryCursorScope = cursorScope;
            source.PropertyDiscoveryCursor = page.HasMore ? page.NextCursor : null;
            run.ContinuationCursor = source.PropertyDiscoveryCursor;
            run.ItemsReceived = records.Count;
            run.ItemsCreated = created;
            run.ItemsUpdated = updated;
            run.ItemsUnchanged = unchanged;
            run.ItemsRejected = rejected;
            run.Status = warnings.Count > 0 || page.Warnings.Count > 0 ? "CompletedWithWarnings" : "Completed";
            run.CompletedUtc = DateTimeOffset.UtcNow;
            source.LastSuccessUtc = run.CompletedUtc;
            source.UpdatedUtc = run.CompletedUtc.Value;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            await transaction.DisposeAsync();
            transaction = null;

            return new DiscoveryExecutionResult(run.Id, run.Status, records.Count, created, updated,
                unchanged, rejected, page.Warnings.Concat(warnings).ToArray())
            { HasMore = page.HasMore, NextCursor = source.PropertyDiscoveryCursor };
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
            run.ErrorSummary = "Discovery was cancelled.";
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
            run.Status = "Failed";
            run.CompletedUtc = DateTimeOffset.UtcNow;
            run.ErrorSummary = exception.Message.Length <= 1000 ? exception.Message : exception.Message[..1000];
            await db.SaveChangesAsync(CancellationToken.None);
            return new DiscoveryExecutionResult(run.Id, run.Status, run.ItemsReceived, 0, 0, 0, 0, []);
        }
    }

    private static void ValidatePage<T>(DiscoveryPage<T> page, string? currentCursor)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(page.Records);
        if (page.HasMore && string.IsNullOrWhiteSpace(page.NextCursor))
            throw new InvalidOperationException("A discovery page marked HasMore must provide a continuation cursor.");
        if (!page.HasMore && page.NextCursor is not null)
            throw new InvalidOperationException("A final discovery page must not provide a continuation cursor.");
        if (page.HasMore && string.Equals(page.NextCursor, currentCursor, StringComparison.Ordinal))
            throw new InvalidOperationException("The discovery continuation cursor did not advance.");
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? NormalizeUrl(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return null;
        var builder = new UriBuilder(uri) { Host = uri.Host.ToLowerInvariant(), Fragment = string.Empty };
        if ((uri.Scheme == Uri.UriSchemeHttp && uri.Port == 80) ||
            (uri.Scheme == Uri.UriSchemeHttps && uri.Port == 443))
            builder.Port = -1;
        var result = builder.Uri.AbsoluteUri;
        return result.EndsWith('/') && builder.Path != "/" ? result.TrimEnd('/') : result;
    }

    private static string HashScope(string? searchText)
    {
        var normalized = (searchText ?? string.Empty).Trim().ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }

    private static string Hash(string? rawJson, string? externalId, string? sourceUrl)
    {
        var value = rawJson ?? $"{externalId}|{sourceUrl}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
}
