namespace AIRealty.Domain.Entities;

public sealed class DealRequestLocation
{
    public long Id { get; set; }
    public long DealRequestId { get; set; }
    public string MatchMode { get; set; } = "Include";
    public string? Region { get; set; }
    public string? City { get; set; }
    public string? District { get; set; }
    public string? Locality { get; set; }
    public string? AddressText { get; set; }
    public int? CenterLatitudeE6 { get; set; }
    public int? CenterLongitudeE6 { get; set; }
    public int? RadiusMeters { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
}
