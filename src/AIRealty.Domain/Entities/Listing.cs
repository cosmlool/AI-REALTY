namespace AIRealty.Domain.Entities;

public sealed class Listing
{
    public long Id { get; set; }
    public long SourceId { get; set; }
    public long? PropertyId { get; set; }
    public string? ExternalId { get; set; }
    public string? SourceUrl { get; set; }
    public string? NormalizedUrl { get; set; }
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? DealType { get; set; } = "Unknown";
    public string? PropertyType { get; set; }
    public string ListingStatus { get; set; } = "Unknown";
    public long? PriceMinor { get; set; }
    public string? CurrencyCode { get; set; }
    public string? PricePeriod { get; set; }
    public long? AreaHundredthsSqm { get; set; }
    public string? Floor { get; set; }
    public int? FloorsTotal { get; set; }
    public string? AddressText { get; set; }
    public string? Region { get; set; }
    public string? City { get; set; }
    public string? District { get; set; }
    public int? LatitudeE6 { get; set; }
    public int? LongitudeE6 { get; set; }
    public DateTimeOffset? PublishedUtc { get; set; }
    public DateTimeOffset? SourceUpdatedUtc { get; set; }
    public DateTimeOffset FirstSeenUtc { get; set; }
    public DateTimeOffset LastSeenUtc { get; set; }
    public string? RawPayloadJson { get; set; }
    public string? ContentHash { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
    public bool IsArchived { get; set; }
}
