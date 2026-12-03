namespace AIRealty.Domain.Entities;

public sealed class OwnerLead
{
    public long Id { get; set; }
    public long ContactId { get; set; }
    public long? PropertyId { get; set; }
    public long? PropertyLeadId { get; set; }
    public string LeadStatus { get; set; } = "New";
    public string ClaimedRole { get; set; } = "Unknown";
    public string VerificationStatus { get; set; } = "Unverified";
    public int? ConfidenceScore { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
}
