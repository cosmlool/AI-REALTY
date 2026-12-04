namespace AIRealty.Application.Contracts;

public sealed record ClientOption(long Id, string DisplayName, string? CompanyName, string ContactType)
{
    public string DisplayLabel => string.IsNullOrWhiteSpace(CompanyName)
        ? DisplayName
        : $"{DisplayName} · {CompanyName}";
}

public sealed record DealRequestListItem(
    long Id,
    string Title,
    string ClientName,
    string? CompanyName,
    string DealType,
    string? PropertyType,
    string Status,
    DateTimeOffset UpdatedUtc);

public sealed record ContactCreateInput(
    string DisplayName,
    string? CompanyName,
    string? Phone,
    string? Email,
    string ContactType);

public sealed record DealRequestLocationInput(
    string MatchMode,
    string? Region,
    string? City,
    string? District,
    string? AddressText,
    IReadOnlyList<DealRequestLocationInput>? Locations = null);

public sealed record DealRequestCreateInput(
    long ContactId,
    string Title,
    string DealType,
    string? PropertyType,
    long? BudgetMinMinor,
    long? BudgetMaxMinor,
    string? CurrencyCode,
    string? PricePeriod,
    long? AreaMinHundredthsSqm,
    long? AreaMaxHundredthsSqm,
    string? RequirementsText,
    string? LocationMatchMode,
    string? Region,
    string? City,
    string? District,
    string? AddressText);

public interface IDealRequestWorkspaceService
{
    Task<IReadOnlyList<ClientOption>> GetClientsAsync(CancellationToken cancellationToken = default);
    Task<ClientOption> CreateClientAsync(ContactCreateInput input, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DealRequestListItem>> GetRequestsAsync(CancellationToken cancellationToken = default);
    Task<long> CreateRequestAsync(DealRequestCreateInput input, CancellationToken cancellationToken = default);
}
