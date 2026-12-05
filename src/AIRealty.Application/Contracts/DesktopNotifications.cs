namespace AIRealty.Application.Contracts;

public sealed record DesktopNotificationPreferences(
    bool IsEnabled,
    bool ViewingRemindersEnabled,
    bool TaskDeadlinesEnabled);

public sealed record DesktopNotificationCandidate(
    long OfferId,
    long DealRequestId,
    string NotificationKey,
    string NotificationType,
    DateTimeOffset ScheduledUtc,
    string Title,
    string Body);

public interface IDesktopNotificationService
{
    Task<DesktopNotificationPreferences> GetPreferencesAsync(CancellationToken cancellationToken = default);
    Task UpdatePreferencesAsync(DesktopNotificationPreferences preferences, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DesktopNotificationCandidate>> GetDueNotificationsAsync(
        DateTimeOffset nowUtc, CancellationToken cancellationToken = default);
    Task MarkDeliveredAsync(DesktopNotificationCandidate notification, DateTimeOffset deliveredUtc,
        CancellationToken cancellationToken = default);
}
