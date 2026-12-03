using System.Collections.Concurrent;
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
    ISourceAdapterCatalog catalog) : IOwnerDiscoveryService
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
            return await DiscoverCoreAsync(sourceId, searchText, propertyAddress, cancellationToken);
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

        try
        {
            if (!source.IsEnabled)
                throw new InvalidOperationException($"Source '{source.Code}' is disabled.");
            if (!catalog.TryGetOwnerDiscoveryAdapter(source.Code, out var adapter) || adapter is null)
                throw new InvalidOperationException($"No owner discovery adapter is registered for source '{source.Code}'.");

            var records = await adapter.DiscoverAsync(
                new OwnerDiscoveryRequest(source.Id, source.ConfigurationJson, null,
                    Clean(searchText), Clean(propertyAddress), 100),
                cancellationToken);

            var created = 0;
            var updated = 0;
            var unchanged = 0;
            var rejected = 0;
            var warnings = new List<string>();
            var batch = new Dictionary<string, (OwnerLead Lead, Contact Contact, ContactEvidence Evidence)>(
                StringComparer.OrdinalIgnoreCase);

            foreach (var record in records)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var evidenceUrl = NormalizeUrl(record.SourceUrl);
                if (evidenceUrl is null || string.IsNullOrWhiteSpace(record.DisplayName) ||
                    string.IsNullOrWhiteSpace(record.EvidenceTitle))
                {
                    rejected++;
                    warnings.Add("Owner record rejected: a valid source URL, display name and evidence title are required.");
                    continue;
                }

                if (!batch.TryGetValue(evidenceUrl, out var tracked))
                {
                    var existingEvidence = await db.ContactEvidence.SingleOrDefaultAsync(
                        x => x.SourceId == source.Id && x.EvidenceUrl == evidenceUrl,
                        cancellationToken);

                    if (existingEvidence?.OwnerLeadId is long existingOwnerLeadId)
                    {
                        var existingLead = await db.OwnerLeads.SingleOrDefaultAsync(
                            x => x.Id == existingOwnerLeadId, cancellationToken);
                        if (existingLead is not null)
                        {
                            var existingContact = await db.Contacts.SingleAsync(
                                x => x.Id == existingLead.ContactId, cancellationToken);
                            tracked = (existingLead, existingContact, existingEvidence);
                            batch[evidenceUrl] = tracked;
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

                if (batch.TryGetValue(evidenceUrl, out tracked))
                {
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
                    tracked.Evidence.EvidenceTitle = record.EvidenceTitle.Trim();
                    tracked.Evidence.EvidenceExcerpt = Clean(record.EvidenceExcerpt);
                    tracked.Evidence.CapturedUtc = observed;
                    tracked.Lead.UpdatedUtc = observed;
                    tracked.Contact.UpdatedUtc = observed;
                    if (changed || tracked.Evidence.EvidenceExcerpt != Clean(record.EvidenceExcerpt))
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
                    EvidenceUrl = evidenceUrl,
                    EvidenceTitle = record.EvidenceTitle.Trim(),
                    EvidenceExcerpt = Clean(record.EvidenceExcerpt),
                    CapturedUtc = observed,
                    VerificationStatus = "Unchecked"
                };

                db.Contacts.Add(contact);
                db.OwnerLeads.Add(lead);
                db.ContactEvidence.Add(evidence);
                // EF temporary keys are fixed after SaveChanges; relationship is assigned below
                // through the generated contact key in the single page save.
                db.OwnerLeads.Entry(lead).Property(x => x.ContactId).CurrentValue = contact.Id;
                db.OwnerLeads.Entry(lead).Property(x => x.ContactId).IsTemporary = true;
                db.ContactEvidence.Entry(evidence).Property(x => x.OwnerLeadId).CurrentValue = lead.Id;
                db.ContactEvidence.Entry(evidence).Property(x => x.OwnerLeadId).IsTemporary = true;
                batch[evidenceUrl] = (lead, contact, evidence);
                created++;
            }

            // Save in two phases so generated FK values are explicit and portable across EF providers.
            await db.SaveChangesAsync(cancellationToken);
            foreach (var item in batch.Values)
            {
                item.Lead.ContactId = item.Contact.Id;
                item.Evidence.OwnerLeadId = item.Lead.Id;
                item.Lead.VerificationStatus = "Unverified";
                item.Evidence.VerificationStatus = "Unchecked";
            }

            run.ItemsReceived = records.Count;
            run.ItemsCreated = created;
            run.ItemsUpdated = updated;
            run.ItemsUnchanged = unchanged;
            run.ItemsRejected = rejected;
            run.Status = warnings.Count > 0 ? "CompletedWithWarnings" : "Completed";
            run.CompletedUtc = DateTimeOffset.UtcNow;
            source.LastSuccessUtc = run.CompletedUtc;
            source.UpdatedUtc = run.CompletedUtc.Value;
            await db.SaveChangesAsync(cancellationToken);

            return new DiscoveryExecutionResult(run.Id, run.Status, records.Count, created,
                updated, unchanged, rejected, warnings);
        }
        catch (OperationCanceledException)
        {
            run.Status = "Cancelled";
            run.CompletedUtc = DateTimeOffset.UtcNow;
            run.ErrorSummary = "Owner discovery was cancelled.";
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        catch (Exception exception)
        {
            run.Status = "Failed";
            run.CompletedUtc = DateTimeOffset.UtcNow;
            run.ErrorSummary = exception.Message.Length <= 1000 ? exception.Message : exception.Message[..1000];
            await db.SaveChangesAsync(CancellationToken.None);
            return new DiscoveryExecutionResult(run.Id, run.Status, run.ItemsReceived, 0, 0, 0, 0, []);
        }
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
