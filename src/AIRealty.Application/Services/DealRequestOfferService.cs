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

        if (normalized == "Viewed")
        {
            offer.NextActionText = null;
            offer.NextActionDueUtc = null;
            offer.NextActionCompletedUtc = now;
        }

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

    public async Task ScheduleViewingAsync(long offerId, DateTimeOffset viewingUtc, string? address,
        DateTimeOffset? reminderUtc, CancellationToken cancellationToken = default)
    {
        var offer = await db.DealRequestOffers.SingleOrDefaultAsync(x => x.Id == offerId, cancellationToken)
            ?? throw new ArgumentException("Предложение не найдено.", nameof(offerId));
        var now = DateTimeOffset.UtcNow;
        viewingUtc = viewingUtc.ToUniversalTime();
        reminderUtc = reminderUtc?.ToUniversalTime();
        if (viewingUtc <= now)
            throw new ArgumentException("Время просмотра должно быть в будущем.", nameof(viewingUtc));
        if (reminderUtc.HasValue && reminderUtc.Value > viewingUtc)
            throw new ArgumentException("Напоминание не может быть позже просмотра.", nameof(reminderUtc));
        if (offer.Status is not ("Proposed" or "Contacted" or "ViewingScheduled"))
            throw new InvalidOperationException("Назначить просмотр можно после предложения клиенту или контакта.");

        var previousStatus = offer.Status;
        offer.Status = "ViewingScheduled";
        offer.ViewingUtc = viewingUtc;
        offer.ViewingAddress = Optional(address);
        offer.ReminderUtc = reminderUtc;
        offer.NextActionText = "Провести просмотр";
        offer.NextActionDueUtc = viewingUtc;
        offer.NextActionCompletedUtc = null;
        offer.UpdatedUtc = now;
        offer.ClosedUtc = null;
        db.DealRequestOfferActivities.Add(new DealRequestOfferActivity
        {
            DealRequestOfferId = offer.Id,
            ActivityType = "ViewingScheduled",
            PreviousStatus = previousStatus,
            NewStatus = "ViewingScheduled",
            Note = $"Просмотр: {viewingUtc:O}; адрес: {offer.ViewingAddress ?? "не указан"}; напоминание: {(reminderUtc.HasValue ? reminderUtc.Value.ToString("O") : "не задано")}",
            OccurredUtc = now
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetNextActionAsync(long offerId, string action, DateTimeOffset dueUtc,
        CancellationToken cancellationToken = default)
    {
        var text = Optional(action);
        if (text is null)
            throw new ArgumentException("Укажите следующее действие.", nameof(action));
        var offer = await db.DealRequestOffers.SingleOrDefaultAsync(x => x.Id == offerId, cancellationToken)
            ?? throw new ArgumentException("Предложение не найдено.", nameof(offerId));
        if (offer.Status is "Deal" or "Rejected")
            throw new InvalidOperationException("Для закрытого предложения нельзя назначить следующее действие.");

        var now = DateTimeOffset.UtcNow;
        offer.NextActionText = text;
        offer.NextActionDueUtc = dueUtc.ToUniversalTime();
        offer.NextActionCompletedUtc = null;
        offer.UpdatedUtc = now;
        db.DealRequestOfferActivities.Add(new DealRequestOfferActivity
        {
            DealRequestOfferId = offer.Id,
            ActivityType = "NextActionSet",
            Note = $"{text} · срок: {offer.NextActionDueUtc:O}",
            OccurredUtc = now
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task CompleteNextActionAsync(long offerId, string? note = null,
        CancellationToken cancellationToken = default)
    {
        var offer = await db.DealRequestOffers.SingleOrDefaultAsync(x => x.Id == offerId, cancellationToken)
            ?? throw new ArgumentException("Предложение не найдено.", nameof(offerId));
        if (string.IsNullOrWhiteSpace(offer.NextActionText) || !offer.NextActionDueUtc.HasValue ||
            offer.NextActionCompletedUtc.HasValue)
            throw new InvalidOperationException("У предложения нет незавершённого следующего действия.");

        var now = DateTimeOffset.UtcNow;
        var completedText = offer.NextActionText;
        offer.NextActionCompletedUtc = now;
        offer.NextActionText = null;
        offer.NextActionDueUtc = null;
        offer.UpdatedUtc = now;
        db.DealRequestOfferActivities.Add(new DealRequestOfferActivity
        {
            DealRequestOfferId = offer.Id,
            ActivityType = "NextActionCompleted",
            Note = $"{completedText}. {Optional(note)}".Trim(),
            OccurredUtc = now
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DealRequestActionItem>> GetActionQueueAsync(string? status = null,
        bool overdueOnly = false, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var rows = await (
            from offer in db.DealRequestOffers.AsNoTracking()
            join request in db.DealRequests.AsNoTracking() on offer.DealRequestId equals request.Id
            join contact in db.Contacts.AsNoTracking() on request.ContactId equals contact.Id
            join listing in db.Listings.AsNoTracking() on offer.ListingId equals listing.Id into listings
            from listing in listings.DefaultIfEmpty()
            join lead in db.PropertyLeads.AsNoTracking() on offer.PropertyLeadId equals lead.Id into leads
            from lead in leads.DefaultIfEmpty()
            where offer.Status != "Deal" && offer.Status != "Rejected"
            select new DealRequestActionItem(
                offer.Id, request.Id, request.Title, contact.DisplayName,
                offer.ListingId.HasValue ? "Listing" : "PropertyLead",
                listing != null ? listing.Title : lead != null ? lead.DisplayName : null,
                offer.Status, offer.ViewingUtc, offer.ReminderUtc, offer.NextActionText,
                offer.NextActionDueUtc, offer.NextActionCompletedUtc, offer.ViewingAddress))
            .ToListAsync(cancellationToken);

        var filtered = rows.Where(x =>
                (string.IsNullOrWhiteSpace(status) || x.Status == status) &&
                (x.NextActionDueUtc.HasValue && !x.NextActionCompletedUtc.HasValue ||
                 x.Status == "ViewingScheduled" && x.ViewingUtc > now))
            .Where(x => !overdueOnly ||
                (x.NextActionDueUtc.HasValue && !x.NextActionCompletedUtc.HasValue && x.NextActionDueUtc < now) ||
                (x.ReminderUtc.HasValue && x.ReminderUtc < now && x.ViewingUtc > now))
            .OrderBy(x => x.NextActionCompletedUtc.HasValue ? DateTimeOffset.MaxValue :
                x.ReminderUtc ?? x.NextActionDueUtc ?? x.ViewingUtc ?? DateTimeOffset.MaxValue)
            .ToList();
        return filtered;
    }

    public async Task<IReadOnlyList<DealRequestCalendarItem>> GetCalendarAsync(
        DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken = default)
    {
        if (fromUtc >= toUtc)
            throw new ArgumentException("Начало календарного периода должно быть раньше окончания.", nameof(toUtc));

        var rows = await (
            from offer in db.DealRequestOffers.AsNoTracking()
            join request in db.DealRequests.AsNoTracking() on offer.DealRequestId equals request.Id
            join contact in db.Contacts.AsNoTracking() on request.ContactId equals contact.Id
            join listing in db.Listings.AsNoTracking() on offer.ListingId equals listing.Id into listings
            from listing in listings.DefaultIfEmpty()
            join lead in db.PropertyLeads.AsNoTracking() on offer.PropertyLeadId equals lead.Id into leads
            from lead in leads.DefaultIfEmpty()
            where offer.ViewingUtc != null || offer.ReminderUtc != null ||
                  offer.NextActionDueUtc != null
            select new
            {
                offer.Id,
                offer.DealRequestId,
                request.Title,
                ClientName = contact.DisplayName,
                PropertyTitle = listing != null ? listing.Title : lead != null ? lead.DisplayName : null,
                ResultKind = offer.ListingId.HasValue ? "Listing" : "PropertyLead",
                RecordId = offer.ListingId ?? offer.PropertyLeadId!.Value,
                offer.Status,
                offer.ViewingUtc,
                offer.ViewingAddress,
                offer.ReminderUtc,
                offer.NextActionText,
                offer.NextActionDueUtc,
                offer.NextActionCompletedUtc
            }).ToListAsync(cancellationToken);

        var events = new List<DealRequestCalendarItem>();
        foreach (var row in rows)
        {
            if (row.ViewingUtc is { } viewing && viewing >= fromUtc && viewing < toUtc)
                events.Add(new DealRequestCalendarItem(row.Id, row.DealRequestId, row.Title, "Viewing",
                    "Просмотр объекта", row.ClientName, row.PropertyTitle, row.ResultKind, row.RecordId,
                    row.Status, viewing, row.ViewingAddress, false));

            if (row.ReminderUtc is { } reminder && reminder >= fromUtc && reminder < toUtc)
                events.Add(new DealRequestCalendarItem(row.Id, row.DealRequestId, row.Title, "Reminder",
                    "Напоминание о просмотре", row.ClientName, row.PropertyTitle, row.ResultKind, row.RecordId,
                    row.Status, reminder, row.ViewingAddress, false));

            if (row.NextActionDueUtc is { } due && row.NextActionCompletedUtc is null &&
                !string.IsNullOrWhiteSpace(row.NextActionText) &&
                !(row.NextActionText == "Провести просмотр" && row.NextActionDueUtc == row.ViewingUtc) &&
                due >= fromUtc && due < toUtc)
                events.Add(new DealRequestCalendarItem(row.Id, row.DealRequestId, row.Title, "Task",
                    row.NextActionText, row.ClientName, row.PropertyTitle, row.ResultKind, row.RecordId,
                    row.Status, due, null, false));
        }

        return events.OrderBy(x => x.OccurredUtc).ThenBy(x => x.EventType, StringComparer.Ordinal).ToList();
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
                offer.ViewingUtc, offer.ViewingAddress, offer.ReminderUtc, offer.NextActionText,
                offer.NextActionDueUtc, offer.NextActionCompletedUtc,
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
            x.ListingUrl ?? x.LeadUrl, x.SavedUtc, x.UpdatedUtc, x.ProposedUtc, x.ClosedUtc,
            x.ViewingUtc, x.ViewingAddress, x.ReminderUtc, x.NextActionText,
            x.NextActionDueUtc, x.NextActionCompletedUtc))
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
