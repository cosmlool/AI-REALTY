namespace AIRealty.Application.Contracts;

public sealed record DealRequestMatchFilter
{
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 50;
    public int MinimumScore { get; init; }
    public string? SourceName { get; init; }
    public string? ResultKind { get; init; }
    public string SortBy { get; init; } = "Score";
}

public sealed record DealRequestMatchResult(
    long DealRequestId,
    string DealRequestTitle,
    string ResultKind,
    long RecordId,
    string SourceName,
    string? SourceUrl,
    string? Title,
    string? City,
    string? District,
    string? AddressText,
    string? PropertyType,
    string? DealType,
    long? PriceMinor,
    string? CurrencyCode,
    string? PricePeriod,
    long? AreaHundredthsSqm,
    int Score,
    IReadOnlyList<string> MatchReasons,
    IReadOnlyList<string> MissingCriteria);

public sealed record DealRequestMatchPage(
    IReadOnlyList<DealRequestMatchResult> Items,
    int TotalCount,
    int Page,
    int PageSize);
