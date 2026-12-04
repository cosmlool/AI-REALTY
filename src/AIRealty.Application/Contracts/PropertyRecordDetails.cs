namespace AIRealty.Application.Contracts;

public sealed record PropertyRecordField(string Label, string? Value);

public sealed record PropertyRecordSnapshot(
    DateTimeOffset ObservedUtc,
    string Status,
    long? PriceMinor,
    string? CurrencyCode,
    string? PricePeriod,
    long? AreaHundredthsSqm,
    string? Title,
    string? AddressText,
    string? ContentHash);

public sealed record PropertyRecordEvidence(
    string EvidenceType,
    string? SourceName,
    string? EvidenceTitle,
    string? EvidenceUrl,
    string? EvidenceExcerpt,
    string VerificationStatus,
    DateTimeOffset CapturedUtc,
    DateTimeOffset? CheckedUtc);

public sealed record PropertyRecordContact(
    string DisplayName,
    string? CompanyName,
    string? Phone,
    string? Email,
    string Role,
    string VerificationStatus,
    int? ConfidenceScore,
    IReadOnlyList<PropertyRecordEvidence> Evidence);

public sealed record PropertyRecordDetails(
    string ResultKind,
    long RecordId,
    string Title,
    string SourceName,
    string? SourceUrl,
    string Status,
    string? RawPayloadJson,
    IReadOnlyList<PropertyRecordField> Fields,
    IReadOnlyList<PropertyRecordSnapshot> History,
    IReadOnlyList<PropertyRecordContact> Contacts,
    string? RelatedPropertyStatus);
