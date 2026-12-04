namespace AIRealty.Application.Contracts;

public sealed record DealRequestOfferItem(
    long Id,
    long DealRequestId,
    string ResultKind,
    long RecordId,
    string Status,
    string? Title,
    string? SourceName,
    string? SourceUrl,
    DateTimeOffset SavedUtc,
    DateTimeOffset UpdatedUtc,
    DateTimeOffset? ProposedUtc,
    DateTimeOffset? ClosedUtc);

public sealed record DealRequestOfferActivityItem(
    long Id,
    string ActivityType,
    string? PreviousStatus,
    string? NewStatus,
    string? Note,
    DateTimeOffset OccurredUtc);

public interface IDealRequestOfferService
{
    Task<long> SaveAsync(long dealRequestId, string resultKind, long recordId, CancellationToken cancellationToken = default);
    Task ChangeStatusAsync(long offerId, string newStatus, string? note = null, CancellationToken cancellationToken = default);
    Task AddNoteAsync(long offerId, string note, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DealRequestOfferItem>> GetOffersAsync(long dealRequestId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DealRequestOfferActivityItem>> GetHistoryAsync(long offerId, CancellationToken cancellationToken = default);
}
