using AIRealty.Application.Abstractions;
using AIRealty.Application.Contracts;
using AIRealty.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AIRealty.Application.Services;

public sealed class DealRequestWorkspaceService(IAppDbContext db) : IDealRequestWorkspaceService
{
    public async Task<IReadOnlyList<ClientOption>> GetClientsAsync(
        CancellationToken cancellationToken = default)
    {
        var clients = await db.Contacts.AsNoTracking()
            .Where(x => !x.IsArchived)
            .Select(x => new ClientOption(x.Id, x.DisplayName, x.CompanyName, x.ContactType))
            .ToListAsync(cancellationToken);

        return clients.OrderBy(x => x.DisplayLabel, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public async Task<ClientOption> CreateClientAsync(
        ContactCreateInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var displayName = Required(input.DisplayName, nameof(input.DisplayName), "Укажите имя или название контакта.");
        var now = DateTimeOffset.UtcNow;
        var phone = Optional(input.Phone);
        var email = Optional(input.Email);

        var contact = new Contact
        {
            DisplayName = displayName,
            CompanyName = Optional(input.CompanyName),
            Phone = phone,
            NormalizedPhone = NormalizePhone(phone),
            Email = email,
            NormalizedEmail = email?.ToUpperInvariant(),
            ContactType = string.IsNullOrWhiteSpace(input.ContactType) ? "Unknown" : input.ContactType.Trim(),
            CreatedUtc = now,
            UpdatedUtc = now
        };

        db.Contacts.Add(contact);
        await db.SaveChangesAsync(cancellationToken);
        return new ClientOption(contact.Id, contact.DisplayName, contact.CompanyName, contact.ContactType);
    }

    public async Task<IReadOnlyList<DealRequestListItem>> GetRequestsAsync(
        CancellationToken cancellationToken = default)
    {
        var items = await (
            from request in db.DealRequests.AsNoTracking()
            join contact in db.Contacts.AsNoTracking() on request.ContactId equals contact.Id
            where !request.IsArchived
            select new DealRequestListItem(
                request.Id, request.Title, contact.DisplayName, contact.CompanyName,
                request.DealType, request.PropertyType, request.Status, request.UpdatedUtc)
        ).ToListAsync(cancellationToken);

        return items.OrderByDescending(x => x.UpdatedUtc).ThenBy(x => x.Id).ToList();
    }

    public async Task<long> CreateRequestAsync(
        DealRequestCreateInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var title = Required(input.Title, nameof(input.Title), "Укажите название заявки.");
        if (input.ContactId <= 0 ||
            !await db.Contacts.AnyAsync(x => x.Id == input.ContactId && !x.IsArchived, cancellationToken))
            throw new ArgumentException("Выберите существующего клиента.", nameof(input.ContactId));

        ValidateRange(input.BudgetMinMinor, input.BudgetMaxMinor, "Бюджет");
        ValidateRange(input.AreaMinHundredthsSqm, input.AreaMaxHundredthsSqm, "Площадь");

        var now = DateTimeOffset.UtcNow;
        var request = new DealRequest
        {
            ContactId = input.ContactId,
            Title = title,
            DealType = string.IsNullOrWhiteSpace(input.DealType) ? "Unknown" : input.DealType.Trim(),
            PropertyType = Optional(input.PropertyType),
            BudgetMinMinor = input.BudgetMinMinor,
            BudgetMaxMinor = input.BudgetMaxMinor,
            CurrencyCode = Optional(input.CurrencyCode)?.ToUpperInvariant(),
            PricePeriod = Optional(input.PricePeriod),
            AreaMinHundredthsSqm = input.AreaMinHundredthsSqm,
            AreaMaxHundredthsSqm = input.AreaMaxHundredthsSqm,
            RequirementsText = Optional(input.RequirementsText),
            Status = "Active",
            Priority = "Normal",
            CreatedUtc = now,
            UpdatedUtc = now
        };

        await using var transaction = await db.BeginTransactionAsync(cancellationToken);
        try
        {
            db.DealRequests.Add(request);
            await db.SaveChangesAsync(cancellationToken);

            var locations = input.Locations?
                .Where(HasLocation)
                .ToList();

            if (locations is { Count: > 0 })
            {
                foreach (var location in locations)
                {
                    db.DealRequestLocations.Add(new DealRequestLocation
                    {
                        DealRequestId = request.Id,
                        MatchMode = NormalizeMatchMode(location.MatchMode),
                        Region = Optional(location.Region),
                        City = Optional(location.City),
                        District = Optional(location.District),
                        AddressText = Optional(location.AddressText),
                        CreatedUtc = now
                    });
                }
                await db.SaveChangesAsync(cancellationToken);
            }
            else if (HasLocation(input))
            {
                db.DealRequestLocations.Add(new DealRequestLocation
                {
                    DealRequestId = request.Id,
                    MatchMode = NormalizeMatchMode(input.LocationMatchMode),
                    Region = Optional(input.Region),
                    City = Optional(input.City),
                    District = Optional(input.District),
                    AddressText = Optional(input.AddressText),
                    CreatedUtc = now
                });
                await db.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return request.Id;
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            db.ClearChangeTracker();
            throw;
        }
    }

    private static void ValidateRange(long? minimum, long? maximum, string label)
    {
        if (minimum is < 0 || maximum is < 0 || (minimum.HasValue && maximum.HasValue && minimum > maximum))
            throw new ArgumentException($"Проверьте диапазон: {label.ToLowerInvariant()} от не может превышать значение до.");
    }

    private static bool HasLocation(DealRequestLocationInput input) =>
        !string.IsNullOrWhiteSpace(input.Region) ||
        !string.IsNullOrWhiteSpace(input.City) ||
        !string.IsNullOrWhiteSpace(input.District) ||
        !string.IsNullOrWhiteSpace(input.AddressText);

    private static string NormalizeMatchMode(string? mode) =>
        string.Equals(mode, "Exclude", StringComparison.OrdinalIgnoreCase) ? "Exclude" : "Include";

    private static bool HasLocation(DealRequestCreateInput input) =>
        !string.IsNullOrWhiteSpace(input.Region) ||
        !string.IsNullOrWhiteSpace(input.City) ||
        !string.IsNullOrWhiteSpace(input.District) ||
        !string.IsNullOrWhiteSpace(input.AddressText);

    private static string Required(string? value, string parameter, string message) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException(message, parameter)
            : value.Trim();

    private static string? Optional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? NormalizePhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone))
            return null;

        var digits = new string(phone.Where(char.IsDigit).ToArray());
        return digits.Length == 0 ? null : digits;
    }
}
