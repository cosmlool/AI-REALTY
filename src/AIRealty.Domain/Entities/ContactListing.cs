namespace AIRealty.Domain.Entities;

public sealed class ContactListing
{
    public long Id { get; set; }
    public long ContactId { get; set; }
    public long ListingId { get; set; }
    public long? DealRequestId { get; set; }
    public string RelationshipType { get; set; } = "Other";
    public string Status { get; set; } = "Active";
    public string? Notes { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
}
