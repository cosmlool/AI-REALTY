using AIRealty.Application.Services;
using AIRealty.Domain.Entities;
using AIRealty.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AIRealty.Infrastructure.Tests;

public sealed class PropertyRecordDetailsServiceTests
{
    [Fact]
    public async Task ListingDetailsIncludeSnapshotAndPropertyContactEvidence()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var now = DateTimeOffset.UtcNow;
        var source = NewSource(now);
        var property = new Property { DisplayName = "БЦ Тверской", City = "Москва", CreatedUtc = now, UpdatedUtc = now };
        var contact = new Contact { DisplayName = "ООО Управление", CompanyName = "ООО Управление", Phone = "+79990000000", ContactType = "Company", CreatedUtc = now, UpdatedUtc = now };
        db.AddRange(source, property, contact);
        await db.SaveChangesAsync();

        var listing = new Listing
        {
            SourceId = source.Id, PropertyId = property.Id, ExternalId = "listing-1",
            SourceUrl = "https://example.test/listing/1", Title = "Аренда офиса",
            ListingStatus = "Active", City = "Москва", FirstSeenUtc = now, LastSeenUtc = now,
            CreatedUtc = now, UpdatedUtc = now
        };
        db.Listings.Add(listing);
        await db.SaveChangesAsync();

        var propertyContact = new PropertyContact
        {
            PropertyId = property.Id, ContactId = contact.Id, Role = "ManagementCompany",
            VerificationStatus = "Verified", ConfidenceScore = 900,
            CreatedUtc = now, UpdatedUtc = now
        };
        db.PropertyContacts.Add(propertyContact);
        db.ContactListings.Add(new ContactListing
        {
            ContactId = contact.Id, ListingId = listing.Id, RelationshipType = "Advertiser",
            Status = "Active", CreatedUtc = now, UpdatedUtc = now
        });
        db.ListingSnapshots.Add(new ListingSnapshot
        {
            ListingId = listing.Id, ObservedUtc = now.AddDays(-1), ListingStatus = "Active",
            PriceMinor = 12500000, CurrencyCode = "RUB", PricePeriod = "Month",
            AreaHundredthsSqm = 8500, Title = "Офис, старая цена", AddressText = "Тверская, 1"
        });
        await db.SaveChangesAsync();

        db.ContactEvidence.Add(new ContactEvidence
        {
            PropertyContactId = propertyContact.Id, SourceId = source.Id,
            EvidenceType = "OfficialWebsite", EvidenceTitle = "Контакты управляющей компании",
            EvidenceUrl = "https://example.test/contacts", EvidenceExcerpt = "Управление объектом",
            VerificationStatus = "Verified", CapturedUtc = now, CheckedUtc = now
        });
        await db.SaveChangesAsync();

        var service = new PropertyRecordDetailsService(db);
        var details = await service.GetAsync("Listing", listing.Id);

        Assert.NotNull(details);
        Assert.Equal("Listing", details.ResultKind);
        Assert.Equal("Тестовый источник", details.SourceName);
        Assert.Equal("https://example.test/listing/1", details.SourceUrl);
        Assert.Contains(details.Fields, x => x.Label == "Подтверждённая карточка объекта");
        var snapshot = Assert.Single(details.History);
        Assert.Equal(12500000, snapshot.PriceMinor);
        Assert.Equal(2, details.Contacts.Count);
        var contactDetails = Assert.Single(details.Contacts.Where(x => x.Role == "ManagementCompany"));
        Assert.Equal("Verified", contactDetails.VerificationStatus);
        var evidence = Assert.Single(contactDetails.Evidence);
        Assert.Equal("https://example.test/contacts", evidence.EvidenceUrl);
        Assert.Equal("Тестовый источник", evidence.SourceName);
        var listingContact = Assert.Single(details.Contacts.Where(x => x.Role.StartsWith("Advertiser")));
        Assert.Contains("Не проверено", listingContact.VerificationStatus);
    }

    [Fact]
    public async Task PropertyLeadDetailsKeepClaimedOwnerRoleUnverifiedAndShowEvidence()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var now = DateTimeOffset.UtcNow;
        var source = NewSource(now);
        var contact = new Contact { DisplayName = "Иван Петров", Phone = "+79991112233", ContactType = "Person", CreatedUtc = now, UpdatedUtc = now };
        db.AddRange(source, contact);
        await db.SaveChangesAsync();

        var lead = new PropertyLead
        {
            SourceId = source.Id, ExternalRecordId = "direct-1",
            SourceUrl = "https://example.test/building/1", DisplayName = "Объект на Садовом",
            City = "Москва", DiscoveryStatus = "New", ConfidenceScore = 650,
            FirstSeenUtc = now, LastSeenUtc = now, CreatedUtc = now, UpdatedUtc = now
        };
        db.PropertyLeads.Add(lead);
        await db.SaveChangesAsync();

        var ownerLead = new OwnerLead
        {
            ContactId = contact.Id, PropertyLeadId = lead.Id, ClaimedRole = "Owner",
            VerificationStatus = "Unverified", ConfidenceScore = 650,
            LeadStatus = "New", CreatedUtc = now, UpdatedUtc = now
        };
        db.OwnerLeads.Add(ownerLead);
        await db.SaveChangesAsync();
        db.ContactEvidence.Add(new ContactEvidence
        {
            OwnerLeadId = ownerLead.Id, SourceId = source.Id, EvidenceType = "PublicPage",
            EvidenceTitle = "Страница с контактами", EvidenceUrl = "https://example.test/person",
            EvidenceExcerpt = "Указан телефон", VerificationStatus = "Unchecked", CapturedUtc = now
        });
        await db.SaveChangesAsync();

        var service = new PropertyRecordDetailsService(db);
        var details = await service.GetAsync("PropertyLead", lead.Id);

        Assert.NotNull(details);
        Assert.Equal("PropertyLead", details.ResultKind);
        Assert.Equal("Кандидат не подтверждён как Property", details.RelatedPropertyStatus);
        var owner = Assert.Single(details.Contacts);
        Assert.Equal("Owner", owner.Role);
        Assert.Equal("Unverified", owner.VerificationStatus);
        Assert.Single(owner.Evidence);
        Assert.Equal("Unchecked", owner.Evidence[0].VerificationStatus);
    }

    private static Source NewSource(DateTimeOffset now) => new()
    {
        Code = "test-source",
        DisplayName = "Тестовый источник",
        AdapterKind = "Test",
        SourceCategory = "Listings",
        CreatedUtc = now,
        UpdatedUtc = now
    };
}
