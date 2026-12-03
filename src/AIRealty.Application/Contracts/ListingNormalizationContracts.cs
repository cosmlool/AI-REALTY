namespace AIRealty.Application.Contracts;

public sealed record NormalizedListingFields(
    string? Title,
    string? Description,
    string DealType,
    string? PropertyType,
    string ListingStatus,
    long? PriceMinor,
    string? CurrencyCode,
    string? PricePeriod,
    long? AreaHundredthsSqm,
    string? Floor,
    int? FloorsTotal,
    string? AddressText,
    string? Region,
    string? City,
    string? District,
    int? LatitudeE6,
    int? LongitudeE6);

public sealed record ListingNormalizationResult(
    bool IsValid,
    NormalizedListingFields? Fields,
    IReadOnlyList<string> Errors);
