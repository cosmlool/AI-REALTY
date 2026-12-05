using AIRealty.Application.Abstractions;
using AIRealty.Application.Contracts;
using AIRealty.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AIRealty.Application.Services;

public sealed class DesktopNotificationService(IAppDbContext db) : IDesktopNotificationService
{
    private static readonly DesktopNotificationPreferences DefaultPreferences = new(true, true, true);

    public async Task<DesktopNotificationPreferences> GetPreferencesAsync(
        CancellationToken cancellationToken = default)
    {
        var settings = await db.DesktopNotificationSettings.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == 1, cancellationToken);
        return settings is null
            ? DefaultPreferences
            : new DesktopNotificationPreferences(
                settings.IsEnabled, settings.ViewingRemindersEnabled, settings.TaskDeadlinesEnabled);
    }

    public async Task UpdatePreferencesAsync(
        DesktopNotificationPreferences preferences, CancellationToken cancellationToken = default)
    {
        var settings = await db.DesktopNotificationSettings.SingleOrDefaultAsync(
            x => x.Id == 1, cancellationToken);
        if (settings is null)
        {
            settings = new DesktopNotificationSettings { Id = 1 };
            db.DesktopNotificationSettings.Add(settings);
        }

        settings.IsEnabled = preferences.IsEnabled;
        settings.ViewingRemindersEnabled = preferences.ViewingRemindersEnabled;
        settings.TaskDeadlinesEnabled = preferences.TaskDeadlinesEnabled;
        settings.UpdatedUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DesktopNotificationCandidate>> GetDueNotificationsAsync(
        DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        var preferences = await GetPreferencesAsync(cancellationToken);
        if (!preferences.IsEnabled ||
            (!preferences.ViewingRemindersEnabled && !preferences.TaskDeadlinesEnabled))
            return [];

        var rows = await (
            from offer in db.DealRequestOffers.AsNoTracking()
            join request in db.DealRequests.AsNoTracking() on offer.DealRequestId equals request.Id
            join contact in db.Contacts.AsNoTracking() on request.ContactId equals contact.Id
            join listing in db.Listings.AsNoTracking() on offer.ListingId equals listing.Id into listings
            from listing in listings.DefaultIfEmpty()
            join lead in db.PropertyLeads.AsNoTracking() on offer.PropertyLeadId equals lead.Id into leads
            from lead in leads.DefaultIfEmpty()
            where offer.Status != "Rejected" && offer.Status != "Deal" &&
                ((preferences.ViewingRemindersEnabled && offer.ReminderUtc != null &&
                    offer.ReminderUtc <= nowUtc && offer.ViewingUtc > nowUtc) ||
                 (preferences.TaskDeadlinesEnabled && offer.NextActionDueUtc != null &&
                    offer.NextActionDueUtc <= nowUtc && offer.NextActionCompletedUtc == null &&
                    offer.NextActionText != null &&
                    !(offer.NextActionText == "Провести просмотр" &&
                      offer.NextActionDueUtc == offer.ViewingUtc)))
            select new
            {
                offer.Id,
                offer.ReminderUtc,
                offer.ViewingUtc,
                offer.NextActionDueUtc,
                offer.NextActionText,
                offer.NextActionCompletedUtc,
                ClientName = contact.DisplayName,
                PropertyTitle = listing != null ? listing.Title : lead != null ? lead.DisplayName : null,
                offer.ViewingAddress
            }).ToListAsync(cancellationToken);

        var candidates = new List<DesktopNotificationCandidate>();
        foreach (var row in rows)
        {
            if (preferences.ViewingRemindersEnabled && row.ReminderUtc is { } reminder &&
                row.ViewingUtc is { } viewing && reminder <= nowUtc && viewing > nowUtc)
            {
                var property = string.IsNullOrWhiteSpace(row.PropertyTitle) ? "объекта" : row.PropertyTitle;
                var address = string.IsNullOrWhiteSpace(row.ViewingAddress) ? string.Empty : $" · {row.ViewingAddress}";
                candidates.Add(new DesktopNotificationCandidate(
                    row.Id,
                    $"offer:{row.Id}:viewing:{reminder.UtcDateTime.Ticks}",
                    "ViewingReminder",
                    reminder,
                    "Скоро просмотр объекта",
                    $"{row.ClientName}: {property}{address}. Начало: {viewing.ToLocalTime():dd.MM HH:mm}."));
            }

            if (preferences.TaskDeadlinesEnabled && row.NextActionDueUtc is { } due &&
                due <= nowUtc && row.NextActionCompletedUtc is null &&
                !string.IsNullOrWhiteSpace(row.NextActionText) &&
                !(row.NextActionText == "Провести просмотр" && row.NextActionDueUtc == row.ViewingUtc))
            {
                var property = string.IsNullOrWhiteSpace(row.PropertyTitle) ? string.Empty : $" · {row.PropertyTitle}";
                candidates.Add(new DesktopNotificationCandidate(
                    row.Id,
                    $"offer:{row.Id}:task:{due.UtcDateTime.Ticks}",
                    "TaskDeadline",
                    due,
                    "Срок задачи по клиенту",
                    $"{row.ClientName}: {row.NextActionText}{property}. Срок: {due.ToLocalTime():dd.MM HH:mm}."));
            }
        }

        var ordered = candidates.OrderBy(x => x.ScheduledUtc).Take(100).ToList();
        if (ordered.Count == 0)
            return ordered;

        var keys = ordered.Select(x => x.NotificationKey).ToArray();
        var delivered = await db.DesktopNotificationDeliveries.AsNoTracking()
            .Where(x => keys.Contains(x.NotificationKey))
            .Select(x => x.NotificationKey)
            .ToListAsync(cancellationToken);
        var deliveredSet = delivered.ToHashSet(StringComparer.Ordinal);
        return ordered.Where(x => !deliveredSet.Contains(x.NotificationKey)).ToList();
    }

    public async Task MarkDeliveredAsync(
        DesktopNotificationCandidate notification, DateTimeOffset deliveredUtc,
        CancellationToken cancellationToken = default)
    {
        var exists = await db.DesktopNotificationDeliveries.AnyAsync(
            x => x.NotificationKey == notification.NotificationKey, cancellationToken);
        if (exists)
            return;

        db.DesktopNotificationDeliveries.Add(new DesktopNotificationDelivery
        {
            DealRequestOfferId = notification.OfferId,
            NotificationKey = notification.NotificationKey,
            NotificationType = notification.NotificationType,
            ScheduledUtc = notification.ScheduledUtc.ToUniversalTime(),
            DeliveredUtc = deliveredUtc.ToUniversalTime()
        });
        await db.SaveChangesAsync(cancellationToken);
    }
}
