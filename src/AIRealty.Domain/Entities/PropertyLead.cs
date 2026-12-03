namespace AIRealty.Domain.Entities;

public sealed class PropertyLead
{
    public long Id { get; set; }
    public long SourceId { get; set; }
    public string? ExternalRecordId { get; set; }
    public string? SourceUrl { get; set; }
    public string? DisplayName { get; set; }
    public string? PropertyType { get; set; }
    public string? AddressText { get; set; }
    public string? Region { get; set; }
    public string? City { get; set; }
    public string? District { get; set; }
    public int? LatitudeE6 { get; set; }
    public int? LongitudeE6 { get; set; }
    public long? ApproxAreaHundredthsSqm { get; set; }
    public string DiscoveryStatus { get; set; } = "New";
    public int? ConfidenceScore { get; set; }
    public string? RawPayloadJson { get; set; }
    public string? ContentHash { get; set; }
    public long? PromotedPropertyId { get; set; }
    public DateTimeOffset FirstSeenUtc { get; set; }
    public DateTimeOffset LastSeenUtc { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
}
