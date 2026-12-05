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
    DateTimeOffset? ClosedUtc,
    DateTimeOffset? ViewingUtc,
    string? ViewingAddress,
    DateTimeOffset? ReminderUtc,
    string? NextActionText,
    DateTimeOffset? NextActionDueUtc,
    DateTimeOffset? NextActionCompletedUtc);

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
    Task ScheduleViewingAsync(long offerId, DateTimeOffset viewingUtc, string? address, DateTimeOffset? reminderUtc, CancellationToken cancellationToken = default);
    Task SetNextActionAsync(long offerId, string action, DateTimeOffset dueUtc, CancellationToken cancellationToken = default);
    Task CompleteNextActionAsync(long offerId, string? note = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DealRequestActionItem>> GetActionQueueAsync(string? status = null, bool overdueOnly = false, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DealRequestCalendarItem>> GetCalendarAsync(DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DealRequestOfferItem>> GetOffersAsync(long dealRequestId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DealRequestOfferActivityItem>> GetHistoryAsync(long offerId, CancellationToken cancellationToken = default);
}

public sealed record DealRequestActionItem(
    long OfferId,
    long DealRequestId,
    string RequestTitle,
    string ClientName,
    string ResultKind,
    string? PropertyTitle,
    string Status,
    DateTimeOffset? ViewingUtc,
    DateTimeOffset? ReminderUtc,
    string? NextActionText,
    DateTimeOffset? NextActionDueUtc,
    DateTimeOffset? NextActionCompletedUtc,
    string? ViewingAddress);


public sealed record DealRequestCalendarItem(
    long OfferId,
    long DealRequestId,
    string RequestTitle,
    string EventType,
    string Title,
    string ClientName,
    string? PropertyTitle,
    string ResultKind,
    long RecordId,
    string Status,
    DateTimeOffset OccurredUtc,
    string? Address,
    bool IsCompleted);
