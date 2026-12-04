using AIRealty.Application.Abstractions;
using AIRealty.Application.Contracts;
using AIRealty.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AIRealty.Application.Services;

public interface IDealRequestMatchingService
{
    Task<DealRequestMatchPage> MatchAsync(
        long dealRequestId,
        DealRequestMatchFilter? filter = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Deterministic first-pass matching. Unknown listing/lead fields are reported as missing,
/// never treated as a match. This service does not confirm property identity or ownership.
/// </summary>
public sealed class DealRequestMatchingService(IAppDbContext db) : IDealRequestMatchingService
{
    private const int LocationWeight = 300;
    private const int DealTypeWeight = 200;
    private const int PropertyTypeWeight = 150;
    private const int AreaWeight = 200;
    private const int BudgetWeight = 150;

    public async Task<DealRequestMatchPage> MatchAsync(
        long dealRequestId,
        DealRequestMatchFilter? filter = null,
        CancellationToken cancellationToken = default)
    {
        if (dealRequestId <= 0)
            throw new ArgumentOutOfRangeException(nameof(dealRequestId));

        filter ??= new DealRequestMatchFilter();
        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);

        var request = await db.DealRequests.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == dealRequestId && !x.IsArchived, cancellationToken);

        if (request is null || !string.Equals(request.Status, "Active", StringComparison.OrdinalIgnoreCase))
            return new DealRequestMatchPage([], 0, page, pageSize);

        var locations = await db.DealRequestLocations.AsNoTracking()
            .Where(x => x.DealRequestId == dealRequestId)
            .ToListAsync(cancellationToken);

        var listings = await (
            from listing in db.Listings.AsNoTracking()
            join source in db.Sources.AsNoTracking() on listing.SourceId equals source.Id
            where !listing.IsArchived
            select new Candidate(
                "Listing", listing.Id, source.DisplayName, listing.SourceUrl, listing.Title,
                listing.Region, listing.City, listing.District, listing.AddressText,
                listing.PropertyType, listing.DealType, listing.PriceMinor,
                listing.CurrencyCode, listing.PricePeriod, listing.AreaHundredthsSqm,
                listing.LatitudeE6, listing.LongitudeE6)
        ).ToListAsync(cancellationToken);

        var leads = await (
            from lead in db.PropertyLeads.AsNoTracking()
            join source in db.Sources.AsNoTracking() on lead.SourceId equals source.Id
            where lead.PromotedPropertyId == null
            select new Candidate(
                "PropertyLead", lead.Id, source.DisplayName, lead.SourceUrl, lead.DisplayName,
                lead.Region, lead.City, lead.District, lead.AddressText,
                lead.PropertyType, null, null, null, null, lead.ApproxAreaHundredthsSqm,
                lead.LatitudeE6, lead.LongitudeE6)
        ).ToListAsync(cancellationToken);

        var matches = listings.Concat(leads)
            .Select(candidate => Score(request, locations, candidate))
            .Where(match => match is not null)
            .Select(match => match!)
            .Where(match => match.Score >= Math.Clamp(filter.MinimumScore, 0, 1000))
            .Where(match => string.IsNullOrWhiteSpace(filter.SourceName) ||
                            match.SourceName.Contains(filter.SourceName.Trim(), StringComparison.OrdinalIgnoreCase))
            .Where(match => string.IsNullOrWhiteSpace(filter.ResultKind) ||
                            Same(match.ResultKind, filter.ResultKind))
            .ToList();

        IOrderedEnumerable<DealRequestMatchResult> ordered = filter.SortBy switch
        {
            "PriceAscending" => matches.OrderBy(x => !x.PriceMinor.HasValue)
                .ThenBy(x => x.PriceMinor),
            "PriceDescending" => matches.OrderBy(x => !x.PriceMinor.HasValue)
                .ThenByDescending(x => x.PriceMinor),
            "AreaAscending" => matches.OrderBy(x => !x.AreaHundredthsSqm.HasValue)
                .ThenBy(x => x.AreaHundredthsSqm),
            "AreaDescending" => matches.OrderBy(x => !x.AreaHundredthsSqm.HasValue)
                .ThenByDescending(x => x.AreaHundredthsSqm),
            "Source" => matches.OrderBy(x => x.SourceName, StringComparer.CurrentCultureIgnoreCase),
            "Title" => matches.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase),
            _ => matches.OrderByDescending(x => x.Score)
        };

        matches = ordered
            .ThenByDescending(x => x.Score)
            .ThenBy(x => x.ResultKind, StringComparer.Ordinal)
            .ThenBy(x => x.RecordId)
            .ToList();

        var totalCount = matches.Count;
        var items = matches.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return new DealRequestMatchPage(items, totalCount, page, pageSize);
    }

    private static DealRequestMatchResult? Score(
        DealRequest request,
        IReadOnlyList<DealRequestLocation> locations,
        Candidate candidate)
    {
        var reasons = new List<string>();
        var missing = new List<string>();
        var earned = 0;
        var possible = 0;

        var includeLocations = locations.Where(x =>
            !string.Equals(x.MatchMode, "Exclude", StringComparison.OrdinalIgnoreCase)).ToList();
        var excludeLocations = locations.Where(x =>
            string.Equals(x.MatchMode, "Exclude", StringComparison.OrdinalIgnoreCase)).ToList();

        if (locations.Count > 0)
        {
            possible += LocationWeight;
            if (excludeLocations.Any(x => LocationMatches(x, candidate)))
                return null;

            if (includeLocations.Count > 0)
            {
                if (!HasLocationData(candidate))
                    missing.Add("Локация объекта не указана");
                else if (includeLocations.Any(x => LocationMatches(x, candidate)))
                {
                    earned += LocationWeight;
                    reasons.Add("Локация соответствует заявке");
                }
                else
                    return null;
            }
            else if (HasLocationData(candidate))
            {
                earned += LocationWeight;
                reasons.Add("Объект не попадает в исключённые локации");
            }
            else
                missing.Add("Недостаточно данных для проверки исключённых локаций");
        }

        if (!string.IsNullOrWhiteSpace(request.DealType))
        {
            possible += DealTypeWeight;
            if (string.IsNullOrWhiteSpace(candidate.DealType))
                missing.Add("Не указан тип сделки");
            else if (!Same(candidate.DealType, request.DealType))
                return null;
            else
            {
                earned += DealTypeWeight;
                reasons.Add("Тип сделки совпадает");
            }
        }

        if (!string.IsNullOrWhiteSpace(request.PropertyType))
        {
            possible += PropertyTypeWeight;
            if (string.IsNullOrWhiteSpace(candidate.PropertyType))
                missing.Add("Не указан тип недвижимости");
            else if (!Same(candidate.PropertyType, request.PropertyType))
                return null;
            else
            {
                earned += PropertyTypeWeight;
                reasons.Add("Тип недвижимости совпадает");
            }
        }

        if (request.AreaMinHundredthsSqm.HasValue || request.AreaMaxHundredthsSqm.HasValue)
        {
            possible += AreaWeight;
            if (!candidate.AreaHundredthsSqm.HasValue)
                missing.Add("Не указана площадь");
            else if ((request.AreaMinHundredthsSqm.HasValue &&
                      candidate.AreaHundredthsSqm.Value < request.AreaMinHundredthsSqm.Value) ||
                     (request.AreaMaxHundredthsSqm.HasValue &&
                      candidate.AreaHundredthsSqm.Value > request.AreaMaxHundredthsSqm.Value))
                return null;
            else
            {
                earned += AreaWeight;
                reasons.Add("Площадь входит в диапазон");
            }
        }

        if (request.BudgetMinMinor.HasValue || request.BudgetMaxMinor.HasValue)
        {
            possible += BudgetWeight;
            if (!candidate.PriceMinor.HasValue)
                missing.Add("Не указана цена");
            else if (!string.IsNullOrWhiteSpace(request.CurrencyCode) &&
                     !Same(request.CurrencyCode, candidate.CurrencyCode))
                missing.Add("Валюта цены отсутствует или не совпадает с валютой заявки");
            else if (!string.IsNullOrWhiteSpace(request.PricePeriod) &&
                     !Same(request.PricePeriod, candidate.PricePeriod))
                missing.Add("Период цены отсутствует или не совпадает с периодом заявки");
            else if ((request.BudgetMinMinor.HasValue &&
                      candidate.PriceMinor.Value < request.BudgetMinMinor.Value) ||
                     (request.BudgetMaxMinor.HasValue &&
                      candidate.PriceMinor.Value > request.BudgetMaxMinor.Value))
                return null;
            else
            {
                earned += BudgetWeight;
                reasons.Add("Цена входит в бюджет");
            }
        }

        var score = possible == 0 ? 0 : (int)Math.Round(earned * 1000d / possible,
            MidpointRounding.AwayFromZero);

        return new DealRequestMatchResult(
            request.Id, request.Title, candidate.ResultKind, candidate.RecordId,
            candidate.SourceName, candidate.SourceUrl, candidate.Title, candidate.City,
            candidate.District, candidate.AddressText, candidate.PropertyType,
            candidate.DealType, candidate.PriceMinor, candidate.CurrencyCode,
            candidate.PricePeriod, candidate.AreaHundredthsSqm, score, reasons, missing);
    }

    private static bool LocationMatches(
        Domain.Entities.DealRequestLocation location,
        Candidate candidate)
    {
        var hasTextCriteria = !string.IsNullOrWhiteSpace(location.Region) ||
                              !string.IsNullOrWhiteSpace(location.City) ||
                              !string.IsNullOrWhiteSpace(location.District) ||
                              !string.IsNullOrWhiteSpace(location.Locality) ||
                              !string.IsNullOrWhiteSpace(location.AddressText);

        if (hasTextCriteria)
        {
            var textMatches =
                (string.IsNullOrWhiteSpace(location.Region) || Same(location.Region, candidate.Region)) &&
                (string.IsNullOrWhiteSpace(location.City) || Same(location.City, candidate.City)) &&
                (string.IsNullOrWhiteSpace(location.District) || Same(location.District, candidate.District)) &&
                (string.IsNullOrWhiteSpace(location.Locality) || Same(location.Locality, candidate.City)) &&
                (string.IsNullOrWhiteSpace(location.AddressText) ||
                 Contains(candidate.AddressText, location.AddressText));
            if (textMatches)
                return true;
        }

        if (location.CenterLatitudeE6.HasValue && location.CenterLongitudeE6.HasValue &&
            location.RadiusMeters.HasValue && candidate.LatitudeE6.HasValue &&
            candidate.LongitudeE6.HasValue)
        {
            return DistanceMeters(location.CenterLatitudeE6.Value, location.CenterLongitudeE6.Value,
                candidate.LatitudeE6.Value, candidate.LongitudeE6.Value) <= location.RadiusMeters.Value;
        }

        return false;
    }

    private static bool HasLocationData(Candidate candidate) =>
        !string.IsNullOrWhiteSpace(candidate.Region) ||
        !string.IsNullOrWhiteSpace(candidate.City) ||
        !string.IsNullOrWhiteSpace(candidate.District) ||
        !string.IsNullOrWhiteSpace(candidate.AddressText) ||
        (candidate.LatitudeE6.HasValue && candidate.LongitudeE6.HasValue);

    private static bool Contains(string? value, string search) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool Same(string? left, string? right) =>
        !string.IsNullOrWhiteSpace(left) && !string.IsNullOrWhiteSpace(right) &&
        string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);

    private static double DistanceMeters(int lat1E6, int lon1E6, int lat2E6, int lon2E6)
    {
        const double earthRadiusMeters = 6_371_000;
        var lat1 = lat1E6 / 1_000_000d * Math.PI / 180d;
        var lat2 = lat2E6 / 1_000_000d * Math.PI / 180d;
        var deltaLat = (lat2E6 - lat1E6) / 1_000_000d * Math.PI / 180d;
        var deltaLon = (lon2E6 - lon1E6) / 1_000_000d * Math.PI / 180d;
        var a = Math.Pow(Math.Sin(deltaLat / 2), 2) +
                Math.Cos(lat1) * Math.Cos(lat2) * Math.Pow(Math.Sin(deltaLon / 2), 2);
        return earthRadiusMeters * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    private sealed record Candidate(
        string ResultKind,
        long RecordId,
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
        int? LatitudeE6,
        int? LongitudeE6);
}
