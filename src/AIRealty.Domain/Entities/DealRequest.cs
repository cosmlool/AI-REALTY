namespace AIRealty.Domain.Entities;

public sealed class DealRequest
{
    public long Id { get; set; }
    public long ContactId { get; set; }
    public required string Title { get; set; }
    public string DealType { get; set; } = "Lease";
    public string? PropertyType { get; set; }
    public long? BudgetMinMinor { get; set; }
    public long? BudgetMaxMinor { get; set; }
    public string? CurrencyCode { get; set; }
    public string? PricePeriod { get; set; }
    public long? AreaMinHundredthsSqm { get; set; }
    public long? AreaMaxHundredthsSqm { get; set; }
    public string? RequirementsText { get; set; }
    public string Status { get; set; } = "Active";
    public string Priority { get; set; } = "Normal";
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
    public bool IsArchived { get; set; }
}
