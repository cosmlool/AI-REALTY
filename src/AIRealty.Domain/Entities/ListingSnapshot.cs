namespace AIRealty.Domain.Entities;

public sealed class ListingSnapshot
{
    public long Id { get; set; }
    public long ListingId { get; set; }
    public long? CollectionRunId { get; set; }
    public DateTimeOffset ObservedUtc { get; set; }
    public string ListingStatus { get; set; } = "Unknown";
    public long? PriceMinor { get; set; }
    public string? CurrencyCode { get; set; }
    public string? PricePeriod { get; set; }
    public long? AreaHundredthsSqm { get; set; }
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? AddressText { get; set; }
    public string? ContentHash { get; set; }
    public string? SnapshotJson { get; set; }
}
