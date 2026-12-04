namespace AIRealty.Domain.Entities;

public sealed class Source
{
    public long Id { get; set; }
    public required string Code { get; set; }
    public required string DisplayName { get; set; }
    public required string AdapterKind { get; set; }
    public required string SourceCategory { get; set; }
    public bool IsEnabled { get; set; } = true;
    public int PollIntervalSeconds { get; set; } = 300;
    public string? ConfigurationJson { get; set; }
    public string? Cursor { get; set; }
    public string? PropertyDiscoveryCursor { get; set; }
    public string? PropertyDiscoveryCursorScope { get; set; }
    public string? OwnerDiscoveryCursor { get; set; }
    public string? OwnerDiscoveryCursorScope { get; set; }
    public DateTimeOffset? LastAttemptUtc { get; set; }
    public DateTimeOffset? LastSuccessUtc { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
}
