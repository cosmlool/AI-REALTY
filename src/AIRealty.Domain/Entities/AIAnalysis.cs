namespace AIRealty.Domain.Entities;

public sealed class AIAnalysis
{
    public long Id { get; set; }
    public long ListingId { get; set; }
    public required string ProviderKey { get; set; }
    public string? ModelKey { get; set; }
    public required string PromptVersion { get; set; }
    public required string OutputSchemaVersion { get; set; }
    public string Status { get; set; } = "Queued";
    public required string InputHash { get; set; }
    public string? Summary { get; set; }
    public string? ResultJson { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public int? TokensInput { get; set; }
    public int? TokensOutput { get; set; }
    public long? CostMinor { get; set; }
    public string? CostCurrencyCode { get; set; }
    public DateTimeOffset RequestedUtc { get; set; }
    public DateTimeOffset? CompletedUtc { get; set; }
}
