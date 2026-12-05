namespace AIRealty.Domain.Entities;

public sealed class DesktopNotificationDelivery
{
    public long Id { get; set; }
    public long DealRequestOfferId { get; set; }
    public string NotificationKey { get; set; } = string.Empty;
    public string NotificationType { get; set; } = string.Empty;
    public DateTimeOffset ScheduledUtc { get; set; }
    public DateTimeOffset DeliveredUtc { get; set; }
}
