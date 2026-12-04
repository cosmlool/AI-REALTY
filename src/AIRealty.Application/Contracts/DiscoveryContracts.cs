namespace AIRealty.Application.Contracts;

public sealed record SourceFetchRequest(
    long SourceId,
    string? ConfigurationJson,
    string? ContinuationCursor,
    DateTimeOffset? ChangedSinceUtc,
    int PageSize);

public sealed record SourceFetchBatch(
    IReadOnlyList<RawListingRecord> Records,
    string? NextCursor,
    bool HasMore,
    IReadOnlyList<string> Warnings);

public sealed record RawListingRecord(
    string? ExternalId,
    string? SourceUrl,
    string? RawJson,
    DateTimeOffset ObservedAtUtc,
    DateTimeOffset? PublishedAtUtc,
    DateTimeOffset? SourceUpdatedAtUtc);

public sealed record DiscoveryPage<T>(
    IReadOnlyList<T> Records,
    string? NextCursor,
    bool HasMore,
    IReadOnlyList<string> Warnings);

public sealed record PropertyDiscoveryRequest(
    long SourceId,
    string? ConfigurationJson,
    string? ContinuationCursor,
    string? SearchText,
    int PageSize);

public sealed record PropertyDiscoveryRecord(
    string? ExternalRecordId,
    string? SourceUrl,
    string? DisplayName,
    string? PropertyType,
    string? AddressText,
    string? Region,
    string? City,
    string? District,
    int? LatitudeE6,
    int? LongitudeE6,
    long? ApproxAreaHundredthsSqm,
    string? RawJson,
    DateTimeOffset ObservedAtUtc);

public sealed record OwnerDiscoveryRequest(
    long SourceId,
    string? ConfigurationJson,
    string? ContinuationCursor,
    string? SearchText,
    string? PropertyAddress,
    int PageSize);

public sealed record OwnerDiscoveryRecord(
    string? ExternalRecordId,
    string? SourceUrl,
    string DisplayName,
    string? CompanyName,
    string? Phone,
    string? Email,
    string ClaimedRole,
    string EvidenceTitle,
    string? EvidenceExcerpt,
    DateTimeOffset ObservedAtUtc);
