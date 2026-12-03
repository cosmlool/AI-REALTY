namespace AIRealty.Domain.Entities;

public sealed class Contact
{
    public long Id { get; set; }
    public required string DisplayName { get; set; }
    public string? CompanyName { get; set; }
    public string? Phone { get; set; }
    public string? NormalizedPhone { get; set; }
    public string? Email { get; set; }
    public string? NormalizedEmail { get; set; }
    public string ContactType { get; set; } = "Unknown";
    public string? Notes { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
    public bool IsArchived { get; set; }
}
