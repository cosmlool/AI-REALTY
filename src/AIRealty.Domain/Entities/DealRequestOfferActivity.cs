namespace AIRealty.Domain.Entities;

public sealed class DealRequestOfferActivity
{
    public long Id { get; set; }
    public long DealRequestOfferId { get; set; }
    public string ActivityType { get; set; } = "Note";
    public string? PreviousStatus { get; set; }
    public string? NewStatus { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset OccurredUtc { get; set; }
}
