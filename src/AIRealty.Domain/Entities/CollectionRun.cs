namespace AIRealty.Domain.Entities;

public sealed class CollectionRun
{
    public long Id { get; set; }
    public long SourceId { get; set; }
    public DateTimeOffset StartedUtc { get; set; }
    public DateTimeOffset? CompletedUtc { get; set; }
    public string Status { get; set; } = "Running";
    public int ItemsReceived { get; set; }
    public int ItemsCreated { get; set; }
    public int ItemsUpdated { get; set; }
    public int ItemsUnchanged { get; set; }
    public int ItemsRejected { get; set; }
    public string? ErrorSummary { get; set; }
    public string? ContinuationCursor { get; set; }
}
