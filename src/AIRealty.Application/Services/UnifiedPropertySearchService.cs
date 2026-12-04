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

        // Keep both branches as SQL-translatable anonymous projections until after UNION ALL.
        // EF Core cannot apply a set operation after a client-side record constructor projection.
        var listingQuery =
            from listing in db.Listings.AsNoTracking()
            join source in db.Sources.AsNoTracking() on listing.SourceId equals source.Id
            where !listing.IsArchived
            select new
            {
                ResultKind = "Listing",
                RecordId = listing.Id,
                SourceId = source.Id,
                SourceName = source.DisplayName,
                SourceUrl = listing.SourceUrl,
                Title = listing.Title,
                Region = listing.Region,
                City = listing.City,
                District = listing.District,
                AddressText = listing.AddressText,
                PropertyType = listing.PropertyType,
                DealType = listing.DealType,
                PriceMinor = listing.PriceMinor,
                CurrencyCode = listing.CurrencyCode,
                PricePeriod = listing.PricePeriod,
                AreaHundredthsSqm = listing.AreaHundredthsSqm,
                Floor = listing.Floor,
                FloorsTotal = listing.FloorsTotal,
                Status = listing.ListingStatus,
                HasContact = listing.PropertyId.HasValue &&
                    (db.OwnerLeads.Any(x => x.PropertyId == listing.PropertyId &&
                        x.VerificationStatus != "Rejected") ||
                     db.PropertyContacts.Any(x => x.PropertyId == listing.PropertyId &&
                        x.VerificationStatus != "Rejected")) ||
                    db.ContactListings.Any(x => x.ListingId == listing.Id && x.Status != "Rejected"),
                HasVerifiedContact = listing.PropertyId.HasValue &&
                    (db.OwnerLeads.Any(x => x.PropertyId == listing.PropertyId &&
                        x.VerificationStatus == "Verified") ||
                     db.PropertyContacts.Any(x => x.PropertyId == listing.PropertyId &&
                        x.VerificationStatus == "Verified")),
                FirstSeenUtc = listing.FirstSeenUtc,
                LastSeenUtc = listing.LastSeenUtc
            };

        var propertyLeadQuery =
            from lead in db.PropertyLeads.AsNoTracking()
            join source in db.Sources.AsNoTracking() on lead.SourceId equals source.Id
            where lead.PromotedPropertyId == null
            select new
            {
                ResultKind = "PropertyLead",
                RecordId = lead.Id,
                SourceId = source.Id,
                SourceName = source.DisplayName,
                SourceUrl = lead.SourceUrl,
                Title = lead.DisplayName,
                Region = lead.Region,
                City = lead.City,
                District = lead.District,
                AddressText = lead.AddressText,
                PropertyType = lead.PropertyType,
                DealType = (string?)null,
                PriceMinor = (long?)null,
                CurrencyCode = (string?)null,
                PricePeriod = (string?)null,
                AreaHundredthsSqm = lead.ApproxAreaHundredthsSqm,
                Floor = (string?)null,
                FloorsTotal = (int?)null,
                Status = lead.DiscoveryStatus,
                HasContact = db.OwnerLeads.Any(x => x.PropertyLeadId == lead.Id &&
                    x.VerificationStatus != "Rejected"),
                HasVerifiedContact = db.OwnerLeads.Any(x => x.PropertyLeadId == lead.Id &&
                    x.VerificationStatus == "Verified"),
                FirstSeenUtc = lead.FirstSeenUtc,
                LastSeenUtc = lead.LastSeenUtc
            };

        var query = listingQuery.Concat(propertyLeadQuery);

        if (!string.IsNullOrWhiteSpace(filter.SearchText))
        {
            var term = filter.SearchText.Trim();
            query = query.Where(x =>
                (x.Title != null && x.Title.Contains(term)) ||
                (x.SourceUrl != null && x.SourceUrl.Contains(term)) ||
                (x.Region != null && x.Region.Contains(term)) ||
                (x.City != null && x.City.Contains(term)) ||
                (x.District != null && x.District.Contains(term)) ||
                (x.AddressText != null && x.AddressText.Contains(term)));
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

        if (!string.IsNullOrWhiteSpace(filter.AddressText))
        {
            var value = filter.AddressText.Trim();
            query = query.Where(x => x.AddressText != null && x.AddressText.Contains(value));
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
        var rows = await query
            .OrderBy(x => x.SourceId)
            .ThenBy(x => x.ResultKind)
            .ThenBy(x => x.RecordId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var items = rows.Select(x => new UnifiedPropertySearchResult(
            x.ResultKind,
            x.RecordId,
            x.SourceId,
            x.SourceName,
            x.SourceUrl,
            x.Title,
            x.Region,
            x.City,
            x.District,
            x.AddressText,
            x.PropertyType,
            x.DealType,
            x.PriceMinor,
            x.CurrencyCode,
            x.PricePeriod,
            x.AreaHundredthsSqm,
            x.Floor,
            x.FloorsTotal,
            x.Status,
            x.HasContact,
            x.HasVerifiedContact,
            x.FirstSeenUtc,
            x.LastSeenUtc)).ToList();

        return new UnifiedPropertySearchPage(items, totalCount, page, pageSize);
    }
}
