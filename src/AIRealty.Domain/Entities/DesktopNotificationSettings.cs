namespace AIRealty.Domain.Entities;

public sealed class DesktopNotificationSettings
{
    public long Id { get; set; } = 1;
    public bool IsEnabled { get; set; } = true;
    public bool ViewingRemindersEnabled { get; set; } = true;
    public bool TaskDeadlinesEnabled { get; set; } = true;
    public DateTimeOffset UpdatedUtc { get; set; }
}
