using AIRealty.Application.Abstractions;
using AIRealty.Application.Contracts;
using AIRealty.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AIRealty.Application.Services;

public interface IPropertyRecordDetailsService
{
    Task<PropertyRecordDetails?> GetAsync(
        string resultKind,
        long recordId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Loads a complete provenance view for a listing or an unpromoted direct-discovery lead.
/// Verification labels are shown as stored; claimed roles are never upgraded by this service.
/// </summary>
public sealed class PropertyRecordDetailsService(IAppDbContext db) : IPropertyRecordDetailsService
{
    public async Task<PropertyRecordDetails?> GetAsync(
        string resultKind,
        long recordId,
        CancellationToken cancellationToken = default)
    {
        if (recordId <= 0)
            throw new ArgumentOutOfRangeException(nameof(recordId));

        return resultKind switch
        {
            "Listing" => await GetListingAsync(recordId, cancellationToken),
            "PropertyLead" => await GetPropertyLeadAsync(recordId, cancellationToken),
            _ => throw new ArgumentException("Unsupported record kind.", nameof(resultKind))
        };
    }

    private async Task<PropertyRecordDetails?> GetListingAsync(long id, CancellationToken ct)
    {
        var listing = await db.Listings.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (listing is null)
            return null;

        var source = await db.Sources.AsNoTracking()
            .Where(x => x.Id == listing.SourceId)
            .Select(x => x.DisplayName)
            .FirstOrDefaultAsync(ct) ?? $"Источник #{listing.SourceId}";

        Property? property = null;
        if (listing.PropertyId.HasValue)
            property = await db.Properties.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == listing.PropertyId.Value, ct);

        var fields = new List<PropertyRecordField>
        {
            Field("Внешний ID", listing.ExternalId),
            Field("Тип сделки", listing.DealType),
            Field("Тип объекта", listing.PropertyType),
            Field("Регион", listing.Region),
            Field("Город", listing.City),
            Field("Район", listing.District),
            Field("Адрес", listing.AddressText),
            Field("Цена", listing.PriceMinor?.ToString()),
            Field("Валюта", listing.CurrencyCode),
            Field("Период цены", listing.PricePeriod),
            Field("Площадь, сотые м²", listing.AreaHundredthsSqm?.ToString()),
            Field("Этаж", listing.Floor),
            Field("Этажей всего", listing.FloorsTotal?.ToString()),
            Field("Опубликовано UTC", listing.PublishedUtc?.ToString("O")),
            Field("Обновлено источником UTC", listing.SourceUpdatedUtc?.ToString("O")),
            Field("Первое обнаружение UTC", listing.FirstSeenUtc.ToString("O")),
            Field("Последнее обнаружение UTC", listing.LastSeenUtc.ToString("O")),
            Field("Связанный Property ID", listing.PropertyId?.ToString()),
            Field("Content hash", listing.ContentHash)
        };

        if (property is not null)
        {
            fields.Add(Field("Подтверждённая карточка объекта", $"Property #{property.Id}"));
            fields.Add(Field("Название объекта", property.DisplayName));
            fields.Add(Field("Площадь объекта, сотые м²", property.TotalAreaHundredthsSqm?.ToString()));
            fields.Add(Field("Примечания объекта", property.Notes));
        }

        var snapshots = await db.ListingSnapshots.AsNoTracking()
            .Where(x => x.ListingId == id)
            .ToListAsync(ct);
        var history = snapshots
            .OrderByDescending(x => x.ObservedUtc)
            .Select(x => new PropertyRecordSnapshot(
                x.ObservedUtc, x.ListingStatus, x.PriceMinor, x.CurrencyCode,
                x.PricePeriod, x.AreaHundredthsSqm, x.Title, x.AddressText, x.ContentHash))
            .ToList();

        var contacts = new List<PropertyRecordContact>();
        contacts.AddRange(await GetListingContactsAsync(listing.Id, ct));
        if (listing.PropertyId.HasValue)
        {
            contacts.AddRange(await GetPropertyContactsAsync(listing.PropertyId.Value, ct));
            contacts.AddRange(await GetOwnerLeadsAsync(listing.PropertyId.Value, null, ct));
        }

        return new PropertyRecordDetails(
            "Listing", listing.Id, listing.Title ?? "Объявление без названия",
            source, listing.SourceUrl, listing.ListingStatus, listing.RawPayloadJson,
            fields, history, contacts, property is null ? null : "Связано с Property");
    }

    private async Task<PropertyRecordDetails?> GetPropertyLeadAsync(long id, CancellationToken ct)
    {
        var lead = await db.PropertyLeads.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (lead is null)
            return null;

        var source = await db.Sources.AsNoTracking()
            .Where(x => x.Id == lead.SourceId)
            .Select(x => x.DisplayName)
            .FirstOrDefaultAsync(ct) ?? $"Источник #{lead.SourceId}";

        var fields = new List<PropertyRecordField>
        {
            Field("Внешний ID записи", lead.ExternalRecordId),
            Field("Тип объекта", lead.PropertyType),
            Field("Регион", lead.Region),
            Field("Город", lead.City),
            Field("Район", lead.District),
            Field("Адрес", lead.AddressText),
            Field("Примерная площадь, сотые м²", lead.ApproxAreaHundredthsSqm?.ToString()),
            Field("Широта E6", lead.LatitudeE6?.ToString()),
            Field("Долгота E6", lead.LongitudeE6?.ToString()),
            Field("Оценка достоверности (0–1000)", lead.ConfidenceScore?.ToString()),
            Field("Статус обнаружения", lead.DiscoveryStatus),
            Field("Первое обнаружение UTC", lead.FirstSeenUtc.ToString("O")),
            Field("Последнее обнаружение UTC", lead.LastSeenUtc.ToString("O")),
            Field("Promoted Property ID", lead.PromotedPropertyId?.ToString()),
            Field("Content hash", lead.ContentHash)
        };

        Property? promoted = null;
        if (lead.PromotedPropertyId.HasValue)
        {
            promoted = await db.Properties.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == lead.PromotedPropertyId.Value, ct);
            if (promoted is not null)
            {
                fields.Add(Field("Подтверждённая карточка объекта", $"Property #{promoted.Id}"));
                fields.Add(Field("Название объекта", promoted.DisplayName));
                fields.Add(Field("Примечания объекта", promoted.Notes));
            }
        }

        var contacts = await GetOwnerLeadsAsync(null, id, ct);
        return new PropertyRecordDetails(
            "PropertyLead", lead.Id, lead.DisplayName ?? "Кандидат объекта без названия",
            source, lead.SourceUrl, lead.DiscoveryStatus, lead.RawPayloadJson,
            fields, Array.Empty<PropertyRecordSnapshot>(), contacts,
            promoted is null ? "Кандидат не подтверждён как Property" : "Связан с Property");
    }

    private async Task<IReadOnlyList<PropertyRecordContact>> GetListingContactsAsync(long listingId, CancellationToken ct)
    {
        var links = await db.ContactListings.AsNoTracking()
            .Where(x => x.ListingId == listingId)
            .ToListAsync(ct);
        var contactIds = links.Select(x => x.ContactId).Distinct().ToArray();
        var contacts = await db.Contacts.AsNoTracking()
            .Where(x => contactIds.Contains(x.Id))
            .ToListAsync(ct);

        return links.Select(link =>
        {
            var contact = contacts.FirstOrDefault(x => x.Id == link.ContactId);
            return new PropertyRecordContact(
                contact?.DisplayName ?? $"Контакт #{link.ContactId}",
                contact?.CompanyName, contact?.Phone, contact?.Email,
                $"{link.RelationshipType} (связь из объявления)",
                $"Не проверено · {link.Status}", null,
                Array.Empty<PropertyRecordEvidence>());
        }).ToList();
    }

    private async Task<IReadOnlyList<PropertyRecordContact>> GetPropertyContactsAsync(long propertyId, CancellationToken ct)
    {
        var links = await db.PropertyContacts.AsNoTracking()
            .Where(x => x.PropertyId == propertyId)
            .ToListAsync(ct);
        var contactIds = links.Select(x => x.ContactId).Distinct().ToArray();
        var contactRows = await db.Contacts.AsNoTracking()
            .Where(x => contactIds.Contains(x.Id))
            .ToListAsync(ct);
        var propertyContactIds = links.Select(x => x.Id).ToArray();
        var evidenceRows = await db.ContactEvidence.AsNoTracking()
            .Where(x => x.PropertyContactId != null && propertyContactIds.Contains(x.PropertyContactId.Value))
            .ToListAsync(ct);
        var sourceNames = await GetSourceNamesAsync(evidenceRows, ct);

        return links.Select(link =>
        {
            var contact = contactRows.FirstOrDefault(x => x.Id == link.ContactId);
            var evidence = evidenceRows.Where(x => x.PropertyContactId == link.Id)
                .OrderByDescending(x => x.CapturedUtc)
                .Select(x => MapEvidence(x, sourceNames))
                .ToList();
            return new PropertyRecordContact(
                contact?.DisplayName ?? $"Контакт #{link.ContactId}",
                contact?.CompanyName, contact?.Phone, contact?.Email,
                link.Role, link.VerificationStatus, link.ConfidenceScore, evidence);
        }).ToList();
    }

    private async Task<IReadOnlyList<PropertyRecordContact>> GetOwnerLeadsAsync(long? propertyId, long? propertyLeadId, CancellationToken ct)
    {
        var query = db.OwnerLeads.AsNoTracking();
        query = propertyId.HasValue
            ? query.Where(x => x.PropertyId == propertyId.Value)
            : query.Where(x => x.PropertyLeadId == propertyLeadId!.Value);
        var leads = await query.ToListAsync(ct);
        var contactIds = leads.Select(x => x.ContactId).Distinct().ToArray();
        var contactRows = await db.Contacts.AsNoTracking()
            .Where(x => contactIds.Contains(x.Id))
            .ToListAsync(ct);
        var ownerLeadIds = leads.Select(x => x.Id).ToArray();
        var evidenceRows = await db.ContactEvidence.AsNoTracking()
            .Where(x => x.OwnerLeadId != null && ownerLeadIds.Contains(x.OwnerLeadId.Value))
            .ToListAsync(ct);
        var sourceNames = await GetSourceNamesAsync(evidenceRows, ct);

        return leads.Select(lead =>
        {
            var contact = contactRows.FirstOrDefault(x => x.Id == lead.ContactId);
            var evidence = evidenceRows.Where(x => x.OwnerLeadId == lead.Id)
                .OrderByDescending(x => x.CapturedUtc)
                .Select(x => MapEvidence(x, sourceNames))
                .ToList();
            return new PropertyRecordContact(
                contact?.DisplayName ?? $"Контакт #{lead.ContactId}",
                contact?.CompanyName, contact?.Phone, contact?.Email,
                lead.ClaimedRole, lead.VerificationStatus, lead.ConfidenceScore, evidence);
        }).ToList();
    }

    private async Task<Dictionary<long, string>> GetSourceNamesAsync(
        IReadOnlyCollection<ContactEvidence> evidence, CancellationToken ct)
    {
        var ids = evidence.Where(x => x.SourceId.HasValue)
            .Select(x => x.SourceId!.Value).Distinct().ToArray();
        return await db.Sources.AsNoTracking()
            .Where(x => ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.DisplayName, ct);
    }

    private static PropertyRecordEvidence MapEvidence(ContactEvidence evidence, IReadOnlyDictionary<long, string> sourceNames) =>
        new(evidence.EvidenceType,
            evidence.SourceId.HasValue && sourceNames.TryGetValue(evidence.SourceId.Value, out var name) ? name : null,
            evidence.EvidenceTitle, evidence.EvidenceUrl, evidence.EvidenceExcerpt,
            evidence.VerificationStatus, evidence.CapturedUtc, evidence.CheckedUtc);

    private static PropertyRecordField Field(string label, string? value) => new(label, value);
}
