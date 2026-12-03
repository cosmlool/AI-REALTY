namespace AIRealty.Domain.Entities;

public sealed class PropertyMatchCandidate
{
    public long Id { get; set; }
    public long ListingIdA { get; set; }
    public long ListingIdB { get; set; }
    public int? MatchScore { get; set; }
    public string? MatchReasonsJson { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTimeOffset? ReviewedUtc { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
}
