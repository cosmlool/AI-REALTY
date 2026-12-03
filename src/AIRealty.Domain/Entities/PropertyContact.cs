namespace AIRealty.Domain.Entities;

public sealed class PropertyContact
{
    public long Id { get; set; }
    public long PropertyId { get; set; }
    public long ContactId { get; set; }
    public string Role { get; set; } = "Unknown";
    public string VerificationStatus { get; set; } = "Unverified";
    public int? ConfidenceScore { get; set; }
    public bool IsPrimary { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
}
