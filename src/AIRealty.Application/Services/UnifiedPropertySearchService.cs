using AIRealty.Application.Abstractions;
using AIRealty.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace AIRealty.Application.Services;

public interface IUnifiedPropertySearchService
{
    Task<UnifiedPropertySearchPage> SearchAsync(
        UnifiedPropertySearchFilter filter,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Searches public listings and direct-discovery leads through one normalized result contract.
/// A PropertyLead remains explicitly marked as a lead and is never represented as a verified Property.
/// </summary>
public sealed class UnifiedPropertySearchService(IAppDbContext db) : IUnifiedPropertySearchService
{
    public async Task<UnifiedPropertySearchPage> SearchAsync(
        UnifiedPropertySearchFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);

        var listingQuery =
            from listing in db.Listings.AsNoTracking()
            join source in db.Sources.AsNoTracking() on listing.SourceId equals source.Id
            where !listing.IsArchived
            select new UnifiedPropertySearchResult(
                "Listing",
                listing.Id,
                source.Id,
                source.DisplayName,
                listing.SourceUrl,
                listing.Title,
                listing.Region,
                listing.City,
                listing.District,
                listing.PropertyType,
                listing.DealType,
                listing.PriceMinor,
                listing.CurrencyCode,
                listing.PricePeriod,
                listing.AreaHundredthsSqm,
                listing.ListingStatus,
                (listing.PropertyId.HasValue && db.OwnerLeads.Any(x => x.PropertyId == listing.PropertyId &&
                    x.VerificationStatus != "Rejected")) ||
                (listing.PropertyId.HasValue && db.PropertyContacts.Any(x => x.PropertyId == listing.PropertyId &&
                    x.VerificationStatus != "Rejected")),
                (listing.PropertyId.HasValue && db.OwnerLeads.Any(x => x.PropertyId == listing.PropertyId &&
                    x.VerificationStatus == "Verified")) ||
                (listing.PropertyId.HasValue && db.PropertyContacts.Any(x => x.PropertyId == listing.PropertyId &&
                    x.VerificationStatus == "Verified")),
                listing.FirstSeenUtc,
                listing.LastSeenUtc);

        var propertyLeadQuery =
            from lead in db.PropertyLeads.AsNoTracking()
            join source in db.Sources.AsNoTracking() on lead.SourceId equals source.Id
            where lead.PromotedPropertyId == null
            select new UnifiedPropertySearchResult(
                "PropertyLead",
                lead.Id,
                source.Id,
                source.DisplayName,
                lead.SourceUrl,
                lead.DisplayName,
                lead.Region,
                lead.City,
                lead.District,
                lead.PropertyType,
                null,
                null,
                null,
                null,
                lead.ApproxAreaHundredthsSqm,
                lead.DiscoveryStatus,
                db.OwnerLeads.Any(x => x.PropertyLeadId == lead.Id &&
                    x.VerificationStatus != "Rejected"),
                db.OwnerLeads.Any(x => x.PropertyLeadId == lead.Id &&
                    x.VerificationStatus == "Verified"),
                lead.FirstSeenUtc,
                lead.LastSeenUtc);

        var query = listingQuery.Concat(propertyLeadQuery);

        if (!string.IsNullOrWhiteSpace(filter.SearchText))
        {
            var term = filter.SearchText.Trim();
            query = query.Where(x =>
                (x.Title != null && x.Title.Contains(term)) ||
                (x.SourceUrl != null && x.SourceUrl.Contains(term)) ||
                (x.Region != null && x.Region.Contains(term)) ||
                (x.City != null && x.City.Contains(term)) ||
                (x.District != null && x.District.Contains(term)));
        }

        if (!string.IsNullOrWhiteSpace(filter.Region))
        {
            var value = filter.Region.Trim();
            query = query.Where(x => x.Region != null && x.Region.Contains(value));
        }

        if (!string.IsNullOrWhiteSpace(filter.City))
        {
            var value = filter.City.Trim();
            query = query.Where(x => x.City != null && x.City.Contains(value));
        }

        if (!string.IsNullOrWhiteSpace(filter.District))
        {
            var value = filter.District.Trim();
            query = query.Where(x => x.District != null && x.District.Contains(value));
        }

        if (!string.IsNullOrWhiteSpace(filter.PropertyType))
        {
            var value = filter.PropertyType.Trim();
            query = query.Where(x => x.PropertyType == value);
        }

        if (!string.IsNullOrWhiteSpace(filter.DealType))
        {
            var value = filter.DealType.Trim();
            query = query.Where(x => x.DealType == value);
        }

        if (filter.MinPriceMinor.HasValue)
            query = query.Where(x => x.PriceMinor >= filter.MinPriceMinor.Value);
        if (filter.MaxPriceMinor.HasValue)
            query = query.Where(x => x.PriceMinor <= filter.MaxPriceMinor.Value);
        if (filter.MinAreaHundredthsSqm.HasValue)
            query = query.Where(x => x.AreaHundredthsSqm >= filter.MinAreaHundredthsSqm.Value);
        if (filter.MaxAreaHundredthsSqm.HasValue)
            query = query.Where(x => x.AreaHundredthsSqm <= filter.MaxAreaHundredthsSqm.Value);
        if (filter.SourceId.HasValue)
            query = query.Where(x => x.SourceId == filter.SourceId.Value);
        if (filter.HasContact.HasValue)
            query = query.Where(x => x.HasContact == filter.HasContact.Value);
        if (filter.HasVerifiedContact.HasValue)
            query = query.Where(x => x.HasVerifiedContact == filter.HasVerifiedContact.Value);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(x => x.LastSeenUtc)
            .ThenBy(x => x.SourceId)
            .ThenBy(x => x.ResultKind)
            .ThenBy(x => x.RecordId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new UnifiedPropertySearchPage(items, totalCount, page, pageSize);
    }
}
