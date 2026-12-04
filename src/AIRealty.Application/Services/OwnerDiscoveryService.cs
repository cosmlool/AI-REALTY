using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using AIRealty.Application.Abstractions;
using AIRealty.Application.Contracts;
using AIRealty.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AIRealty.Application.Services;

public interface IOwnerDiscoveryService
{
    Task<DiscoveryExecutionResult> DiscoverAsync(
        long sourceId,
        string? searchText,
        string? propertyAddress,
        CancellationToken cancellationToken);
}

/// <summary>
/// Persists owner/contact candidates with source evidence. All discovered roles remain unverified.
/// </summary>
public sealed class OwnerDiscoveryService(
    IAppDbContext db,
    ISourceAdapterCatalog catalog,
    ISourceExecutionLeaseManager leaseManager) : IOwnerDiscoveryService
{
    private static readonly ConcurrentDictionary<long, SemaphoreSlim> SourceLocks = new();

    public async Task<DiscoveryExecutionResult> DiscoverAsync(
        long sourceId,
        string? searchText,
        string? propertyAddress,
        CancellationToken cancellationToken)
    {
        var gate = SourceLocks.GetOrAdd(sourceId, static _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, cancellationToken))
            throw new InvalidOperationException($"An owner discovery run for source {sourceId} is already active.");

        try
        {
            await using var lease = await leaseManager.AcquireAsync(sourceId, cancellationToken);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.LostToken);
            return await DiscoverCoreAsync(sourceId, searchText, propertyAddress, linked.Token);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<DiscoveryExecutionResult> DiscoverCoreAsync(
        long sourceId,
        string? searchText,
        string? propertyAddress,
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
            if (!catalog.TryGetOwnerDiscoveryAdapter(source.Code, out var adapter) || adapter is null)
                throw new InvalidOperationException($"No owner discovery adapter is registered for source '{source.Code}'.");

            var cursorScope = HashScope(searchText, propertyAddress);
            var requestCursor = source.OwnerDiscoveryCursorScope == cursorScope
                ? source.OwnerDiscoveryCursor : null;
            var page = await adapter.DiscoverAsync(
                new OwnerDiscoveryRequest(source.Id, source.ConfigurationJson, requestCursor,
                    Clean(searchText), Clean(propertyAddress), 100),
                cancellationToken);
            ValidatePage(page, requestCursor);
            var records = page.Records;
            if (records.Count > 100)
                throw new InvalidOperationException("The owner discovery adapter returned more than the requested page size.");

            // Persist the owner/contact/evidence graph and successful run summary atomically.
            transaction = await db.BeginTransactionAsync(cancellationToken);

            var created = 0;
            var updated = 0;
            var unchanged = 0;
            var rejected = 0;
            var warnings = new List<string>();
            var batch = new Dictionary<string, TrackedOwnerEvidence>(
                StringComparer.Ordinal);
            var newItems = new List<TrackedOwnerEvidence>();

            foreach (var record in records)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var evidenceUrl = NormalizeUrl(record.SourceUrl);
                var externalRecordId = Clean(record.ExternalRecordId);
                if ((evidenceUrl is null && externalRecordId is null) ||
                    string.IsNullOrWhiteSpace(record.DisplayName) ||
                    string.IsNullOrWhiteSpace(record.EvidenceTitle))
                {
                    rejected++;
                    warnings.Add("Owner record rejected: a stable external record ID or valid HTTP(S) URL, display name and evidence title are required.");
                    continue;
                }

                var identityKey = externalRecordId is not null
                    ? $"id:{externalRecordId}"
                    : $"url:{evidenceUrl}";
                batch.TryGetValue(identityKey, out var tracked);
                TrackedOwnerEvidence? byUrl = null;
                if (evidenceUrl is not null)
                    batch.TryGetValue($"url:{evidenceUrl}", out byUrl);
                if (tracked is not null && byUrl is not null && !ReferenceEquals(tracked.Evidence, byUrl.Evidence))
                {
                    rejected++;
                    warnings.Add("Owner record rejected: external ID and source URL point to different records.");
                    continue;
                }
                tracked ??= byUrl;

                if (tracked is null)
                {
                    ContactEvidence? byExternalId = null;
                    ContactEvidence? byEvidenceUrl = null;
                    if (externalRecordId is not null)
                    {
                        byExternalId = await db.ContactEvidence.SingleOrDefaultAsync(
                            x => x.SourceId == source.Id && x.ExternalRecordId == externalRecordId,
                            cancellationToken);
                    }
                    if (evidenceUrl is not null)
                    {
                        byEvidenceUrl = await db.ContactEvidence.SingleOrDefaultAsync(
                            x => x.SourceId == source.Id && x.EvidenceUrl == evidenceUrl,
                            cancellationToken);
                    }
                    if (byExternalId is not null && byEvidenceUrl is not null &&
                        byExternalId.Id != byEvidenceUrl.Id)
                    {
                        rejected++;
                        warnings.Add("Owner record rejected: external ID and source URL match different saved records.");
                        continue;
                    }

                    var existingEvidence = byExternalId ?? byEvidenceUrl;
                    if (existingEvidence?.OwnerLeadId is long existingOwnerLeadId)
                    {
                        var existingLead = await db.OwnerLeads.SingleOrDefaultAsync(
                            x => x.Id == existingOwnerLeadId, cancellationToken);
                        if (existingLead is not null)
                        {
                            if (externalRecordId is not null &&
                                existingEvidence.ExternalRecordId is not null &&
                                existingEvidence.ExternalRecordId != externalRecordId)
                            {
                                rejected++;
                                warnings.Add("Owner record rejected: the source URL is already assigned to a different external record ID.");
                                continue;
                            }
                            var existingContact = await db.Contacts.SingleAsync(
                                x => x.Id == existingLead.ContactId, cancellationToken);
                            tracked = new TrackedOwnerEvidence(existingLead, existingContact, existingEvidence);
                        }
                    }
                }
                var observed = record.ObservedAtUtc == default
                    ? DateTimeOffset.UtcNow : record.ObservedAtUtc.ToUniversalTime();
                var displayName = record.DisplayName.Trim();
                var companyName = Clean(record.CompanyName);
                var phone = Clean(record.Phone);
                var email = NormalizeEmail(record.Email);
                var claimedRole = string.IsNullOrWhiteSpace(record.ClaimedRole)
                    ? "Unknown" : record.ClaimedRole.Trim();

                if (tracked is not null)
                {
                    batch[identityKey] = tracked;
                    if (evidenceUrl is not null)
                        batch[$"url:{evidenceUrl}"] = tracked;
                    var changed = false;
                    if (!string.Equals(tracked.Contact.DisplayName, displayName, StringComparison.Ordinal))
                    {
                        tracked.Contact.DisplayName = displayName;
                        changed = true;
                    }
                    if (companyName is not null && tracked.Contact.CompanyName != companyName)
                    {
                        tracked.Contact.CompanyName = companyName;
                        changed = true;
                    }
                    if (phone is not null && tracked.Contact.Phone != phone)
                    {
                        tracked.Contact.Phone = phone;
                        tracked.Contact.NormalizedPhone = NormalizePhone(phone);
                        changed = true;
                    }
                    if (email is not null && tracked.Contact.Email != email)
                    {
                        tracked.Contact.Email = email;
                        tracked.Contact.NormalizedEmail = email;
                        changed = true;
                    }
                    if (tracked.Lead.ClaimedRole != claimedRole)
                    {
                        tracked.Lead.ClaimedRole = claimedRole;
                        changed = true;
                    }
                    var title = record.EvidenceTitle.Trim();
                    var excerpt = Clean(record.EvidenceExcerpt);
                    if (tracked.Evidence.EvidenceTitle != title || tracked.Evidence.EvidenceExcerpt != excerpt ||
                        (externalRecordId is not null && tracked.Evidence.ExternalRecordId != externalRecordId) ||
                        (evidenceUrl is not null && tracked.Evidence.EvidenceUrl != evidenceUrl))
                        changed = true;
                    tracked.Evidence.ExternalRecordId = externalRecordId ?? tracked.Evidence.ExternalRecordId;
                    tracked.Evidence.EvidenceUrl = evidenceUrl ?? tracked.Evidence.EvidenceUrl;
                    tracked.Evidence.EvidenceTitle = title;
                    tracked.Evidence.EvidenceExcerpt = excerpt;
                    tracked.Evidence.CapturedUtc = observed;
                    tracked.Lead.UpdatedUtc = observed;
                    tracked.Contact.UpdatedUtc = observed;
                    if (changed)
                        updated++;
                    else
                        unchanged++;
                    continue;
                }

                var contact = new Contact
                {
                    DisplayName = displayName,
                    CompanyName = companyName,
                    Phone = phone,
                    NormalizedPhone = phone is null ? null : NormalizePhone(phone),
                    Email = email,
                    NormalizedEmail = email,
                    ContactType = companyName is null ? "PersonOrUnknown" : "OrganizationOrRepresentative",
                    CreatedUtc = observed,
                    UpdatedUtc = observed
                };
                var lead = new OwnerLead
                {
                    ContactId = 0,
                    LeadStatus = "New",
                    ClaimedRole = claimedRole,
                    VerificationStatus = "Unverified",
                    CreatedUtc = observed,
                    UpdatedUtc = observed
                };
                var evidence = new ContactEvidence
                {
                    SourceId = source.Id,
                    OwnerLeadId = null,
                    EvidenceType = "PublicSource",
                    ExternalRecordId = externalRecordId,
                    EvidenceUrl = evidenceUrl,
                    EvidenceTitle = record.EvidenceTitle.Trim(),
                    EvidenceExcerpt = Clean(record.EvidenceExcerpt),
                    CapturedUtc = observed,
                    VerificationStatus = "Unchecked"
                };

                db.Contacts.Add(contact);
                var newTracked = new TrackedOwnerEvidence(lead, contact, evidence);
                newItems.Add(newTracked);
                batch[identityKey] = newTracked;
                if (evidenceUrl is not null)
                    batch[$"url:{evidenceUrl}"] = newTracked;
                created++;
            }

            // Persist generated keys in dependency order; no navigation properties are required by the contract.
            await db.SaveChangesAsync(cancellationToken);
            foreach (var item in newItems)
            {
                item.Lead.ContactId = item.Contact.Id;
                db.OwnerLeads.Add(item.Lead);
            }
            await db.SaveChangesAsync(cancellationToken);
            foreach (var item in newItems)
            {
                item.Evidence.OwnerLeadId = item.Lead.Id;
                db.ContactEvidence.Add(item.Evidence);
            }

            source.OwnerDiscoveryCursorScope = cursorScope;
            source.OwnerDiscoveryCursor = page.HasMore ? page.NextCursor : null;
            run.ContinuationCursor = source.OwnerDiscoveryCursor;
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

            return new DiscoveryExecutionResult(run.Id, run.Status, records.Count, created,
                updated, unchanged, rejected, page.Warnings.Concat(warnings).ToArray())
            { HasMore = page.HasMore, NextCursor = source.OwnerDiscoveryCursor };
        }
        catch (OperationCanceledException)
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                await transaction.DisposeAsync();
                transaction = null;
            }

            // Rollback does not reset EF's in-memory states. Clear them before recording the run outcome.
            db.ClearChangeTracker();
            run = await db.CollectionRuns.SingleAsync(x => x.Id == run.Id, CancellationToken.None);
            run.Status = "Cancelled";
            run.CompletedUtc = DateTimeOffset.UtcNow;
            run.ErrorSummary = "Owner discovery was cancelled.";
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        catch (Exception exception)
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                await transaction.DisposeAsync();
                transaction = null;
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

    private sealed record TrackedOwnerEvidence(OwnerLead Lead, Contact Contact, ContactEvidence Evidence);

    private static string HashScope(string? searchText, string? propertyAddress)
    {
        var normalized = string.Join("\n",
            (searchText ?? string.Empty).Trim().ToUpperInvariant(),
            (propertyAddress ?? string.Empty).Trim().ToUpperInvariant());
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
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

    private static string? NormalizeEmail(string? value)
    {
        var email = Clean(value);
        return email is null ? null : email.ToLowerInvariant();
    }

    private static string NormalizePhone(string value)
    {
        var digits = new string(value.Where(char.IsDigit).ToArray());
        return digits.Length > 0 && value.TrimStart().StartsWith('+') ? $"+{digits}" : digits;
    }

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
}
