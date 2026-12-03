namespace AIRealty.Domain.Entities;

public sealed class ContactEvidence
{
    public long Id { get; set; }
    public long? PropertyContactId { get; set; }
    public long? OwnerLeadId { get; set; }
    public long? SourceId { get; set; }
    public string EvidenceType { get; set; } = "Other";
    public string? ExternalRecordId { get; set; }
    public string? EvidenceUrl { get; set; }
    public string? EvidenceTitle { get; set; }
    public string? EvidenceExcerpt { get; set; }
    public DateTimeOffset CapturedUtc { get; set; }
    public DateTimeOffset? CheckedUtc { get; set; }
    public string VerificationStatus { get; set; } = "Unchecked";
    public string? Notes { get; set; }
}
