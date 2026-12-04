namespace AIRealty.Application.Contracts;

public sealed record UnifiedPropertySearchFilter
{
    public string? SearchText { get; init; }
    public string? Region { get; init; }
    public string? City { get; init; }
    public string? District { get; init; }
    public string? AddressText { get; init; }
    public string? PropertyType { get; init; }
    public string? DealType { get; init; }
    public long? MinPriceMinor { get; init; }
    public long? MaxPriceMinor { get; init; }
    public long? MinAreaHundredthsSqm { get; init; }
    public long? MaxAreaHundredthsSqm { get; init; }
    public long? SourceId { get; init; }
    public bool? HasContact { get; init; }
    public bool? HasVerifiedContact { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 50;
}

public sealed record UnifiedPropertySearchResult(
    string ResultKind,
    long RecordId,
    long SourceId,
    string SourceName,
    string? SourceUrl,
    string? Title,
    string? Region,
    string? City,
    string? District,
    string? AddressText,
    string? PropertyType,
    string? DealType,
    long? PriceMinor,
    string? CurrencyCode,
    string? PricePeriod,
    long? AreaHundredthsSqm,
    string? Floor,
    int? FloorsTotal,
    string Status,
    bool HasContact,
    bool HasVerifiedContact,
    DateTimeOffset FirstSeenUtc,
    DateTimeOffset LastSeenUtc);

public sealed record UnifiedPropertySearchPage(
    IReadOnlyList<UnifiedPropertySearchResult> Items,
    int TotalCount,
    int Page,
    int PageSize);
