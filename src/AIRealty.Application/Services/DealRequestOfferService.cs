using AIRealty.Application.Abstractions;
using AIRealty.Application.Contracts;
using AIRealty.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AIRealty.Application.Services;

public sealed class DealRequestOfferService(IAppDbContext db) : IDealRequestOfferService
{
    private static readonly IReadOnlyDictionary<string, string[]> AllowedTransitions =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["New"] = ["Proposed", "Contacted", "Rejected"],
            ["Proposed"] = ["Contacted", "ViewingScheduled", "Rejected"],
            ["Contacted"] = ["ViewingScheduled", "Rejected"],
            ["ViewingScheduled"] = ["Viewed", "Deal", "Rejected"],
            ["Viewed"] = ["Proposed", "Contacted", "Deal", "Rejected"],
            ["Rejected"] = ["Proposed"],
            ["Deal"] = []
        };

    public async Task<long> SaveAsync(long dealRequestId, string resultKind, long recordId,
        CancellationToken cancellationToken = default)
    {
        if (dealRequestId <= 0 || recordId <= 0)
            throw new ArgumentOutOfRangeException(nameof(recordId));
        if (resultKind is not ("Listing" or "PropertyLead"))
            throw new ArgumentException("Поддерживаются только Listing и PropertyLead.", nameof(resultKind));

        if (!await db.DealRequests.AnyAsync(x => x.Id == dealRequestId && !x.IsArchived, cancellationToken))
            throw new ArgumentException("Заявка не найдена или архивирована.", nameof(dealRequestId));

        long? listingId = resultKind == "Listing" ? recordId : null;
        long? propertyLeadId = resultKind == "PropertyLead" ? recordId : null;
        var exists = resultKind == "Listing"
            ? await db.Listings.AnyAsync(x => x.Id == recordId, cancellationToken)
            : await db.PropertyLeads.AnyAsync(x => x.Id == recordId, cancellationToken);
        if (!exists)
            throw new ArgumentException("Результат подбора не найден.", nameof(recordId));

        var existing = await db.DealRequestOffers.FirstOrDefaultAsync(x =>
            x.DealRequestId == dealRequestId &&
            (listingId.HasValue ? x.ListingId == listingId : x.PropertyLeadId == propertyLeadId),
            cancellationToken);
        if (existing is not null)
            return existing.Id;

        var now = DateTimeOffset.UtcNow;
        var offer = new DealRequestOffer
        {
            DealRequestId = dealRequestId,
            ListingId = listingId,
            PropertyLeadId = propertyLeadId,
            Status = "New",
            SavedUtc = now,
            UpdatedUtc = now
        };

        await using var transaction = await db.BeginTransactionAsync(cancellationToken);
        try
        {
            db.DealRequestOffers.Add(offer);
            await db.SaveChangesAsync(cancellationToken);
            db.DealRequestOfferActivities.Add(new DealRequestOfferActivity
            {
                DealRequestOfferId = offer.Id,
                ActivityType = "Saved",
                NewStatus = "New",
                Note = "Объект добавлен в предложения по заявке",
                OccurredUtc = now
            });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return offer.Id;
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            db.ClearChangeTracker();
            throw;
        }
    }

    public async Task ChangeStatusAsync(long offerId, string newStatus, string? note = null,
        CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeStatus(newStatus);
        var offer = await db.DealRequestOffers.SingleOrDefaultAsync(x => x.Id == offerId, cancellationToken)
            ?? throw new ArgumentException("Предложение не найдено.", nameof(offerId));
        if (!AllowedTransitions.TryGetValue(offer.Status, out var allowed) || !allowed.Contains(normalized))
            throw new InvalidOperationException($"Недопустимый переход статуса: {offer.Status} → {normalized}.");

        var now = DateTimeOffset.UtcNow;
        var previous = offer.Status;
        offer.Status = normalized;
        offer.UpdatedUtc = now;
        if (normalized == "Proposed" && offer.ProposedUtc is null)
            offer.ProposedUtc = now;
        if (normalized is "Rejected" or "Deal")
            offer.ClosedUtc = now;
        else
            offer.ClosedUtc = null;

        db.DealRequestOfferActivities.Add(new DealRequestOfferActivity
        {
            DealRequestOfferId = offer.Id,
            ActivityType = "StatusChanged",
            PreviousStatus = previous,
            NewStatus = normalized,
            Note = Optional(note),
            OccurredUtc = now
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task AddNoteAsync(long offerId, string note, CancellationToken cancellationToken = default)
    {
        var text = Optional(note);
        if (text is null)
            throw new ArgumentException("Заметка не может быть пустой.", nameof(note));
        if (!await db.DealRequestOffers.AnyAsync(x => x.Id == offerId, cancellationToken))
            throw new ArgumentException("Предложение не найдено.", nameof(offerId));

        db.DealRequestOfferActivities.Add(new DealRequestOfferActivity
        {
            DealRequestOfferId = offerId,
            ActivityType = "Note",
            Note = text,
            OccurredUtc = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DealRequestOfferItem>> GetOffersAsync(long dealRequestId,
        CancellationToken cancellationToken = default)
    {
        var rows = await (
            from offer in db.DealRequestOffers.AsNoTracking()
            join request in db.DealRequests.AsNoTracking() on offer.DealRequestId equals request.Id
            join listing in db.Listings.AsNoTracking() on offer.ListingId equals listing.Id into listings
            from listing in listings.DefaultIfEmpty()
            join lead in db.PropertyLeads.AsNoTracking() on offer.PropertyLeadId equals lead.Id into leads
            from lead in leads.DefaultIfEmpty()
            join listingSource in db.Sources.AsNoTracking() on listing.SourceId equals listingSource.Id into listingSources
            from listingSource in listingSources.DefaultIfEmpty()
            join leadSource in db.Sources.AsNoTracking() on lead.SourceId equals leadSource.Id into leadSources
            from leadSource in leadSources.DefaultIfEmpty()
            where offer.DealRequestId == dealRequestId
            select new
            {
                offer.Id, offer.DealRequestId, offer.ListingId, offer.PropertyLeadId,
                offer.Status, offer.SavedUtc, offer.UpdatedUtc, offer.ProposedUtc, offer.ClosedUtc,
                ListingTitle = listing == null ? null : listing.Title,
                LeadTitle = lead == null ? null : lead.DisplayName,
                ListingUrl = listing == null ? null : listing.SourceUrl,
                LeadUrl = lead == null ? null : lead.SourceUrl,
                ListingSource = listingSource == null ? null : listingSource.DisplayName,
                LeadSource = leadSource == null ? null : leadSource.DisplayName
            }).ToListAsync(cancellationToken);

        return rows.Select(x => new DealRequestOfferItem(
            x.Id, x.DealRequestId, x.ListingId.HasValue ? "Listing" : "PropertyLead",
            x.ListingId ?? x.PropertyLeadId!.Value, x.Status,
            x.ListingTitle ?? x.LeadTitle, x.ListingSource ?? x.LeadSource,
            x.ListingUrl ?? x.LeadUrl, x.SavedUtc, x.UpdatedUtc, x.ProposedUtc, x.ClosedUtc))
            .OrderByDescending(x => x.UpdatedUtc).ToList();
    }

    public async Task<IReadOnlyList<DealRequestOfferActivityItem>> GetHistoryAsync(long offerId,
        CancellationToken cancellationToken = default) =>
        (await db.DealRequestOfferActivities.AsNoTracking()
            .Where(x => x.DealRequestOfferId == offerId)
            .Select(x => new DealRequestOfferActivityItem(
                x.Id, x.ActivityType, x.PreviousStatus, x.NewStatus, x.Note, x.OccurredUtc))
            .ToListAsync(cancellationToken))
        .OrderBy(x => x.OccurredUtc).ThenBy(x => x.Id).ToList();

    private static string NormalizeStatus(string status)
    {
        var value = Optional(status);
        return value is not null && AllowedTransitions.ContainsKey(value)
            ? value
            : throw new ArgumentException("Неизвестный статус предложения.", nameof(status));
    }

    private static string? Optional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
