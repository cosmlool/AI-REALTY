namespace AIRealty.Domain.Entities;

public sealed class Property
{
    public long Id { get; set; }
    public string? DisplayName { get; set; }
    public string? PropertyType { get; set; }
    public string? AddressText { get; set; }
    public string? Region { get; set; }
    public string? City { get; set; }
    public string? District { get; set; }
    public int? LatitudeE6 { get; set; }
    public int? LongitudeE6 { get; set; }
    public long? TotalAreaHundredthsSqm { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
    public bool IsArchived { get; set; }
}
