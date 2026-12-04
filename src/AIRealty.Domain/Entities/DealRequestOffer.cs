namespace AIRealty.Domain.Entities;

public sealed class DealRequestOffer
{
    public long Id { get; set; }
    public long DealRequestId { get; set; }
    public long? ListingId { get; set; }
    public long? PropertyLeadId { get; set; }
    public string Status { get; set; } = "New";
    public DateTimeOffset SavedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
    public DateTimeOffset? ProposedUtc { get; set; }
    public DateTimeOffset? ClosedUtc { get; set; }
}
