using AIRealty.Application.Contracts;
using AIRealty.Application.Services;
using AIRealty.Domain.Entities;
using AIRealty.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AIRealty.Infrastructure.Tests;

public sealed class UnifiedPropertySearchServiceTests
{
    [Fact]
    public async Task ReturnsListingsAndDirectDiscoveryLeadsInOnePageWithDistinctKinds()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var now = DateTimeOffset.UtcNow;
        var source = new Source
        {
            Code = "test-source",
            DisplayName = "Тестовый источник",
            AdapterKind = "Test",
            SourceCategory = "Listings",
            CreatedUtc = now,
            UpdatedUtc = now
        };
        db.Sources.Add(source);
        await db.SaveChangesAsync();

        db.Listings.Add(new Listing
        {
            SourceId = source.Id,
            ExternalId = "listing-1",
            SourceUrl = "https://example.test/listing/1",
            Title = "Офис на Тверской",
            Region = "Москва",
            City = "Москва",
            District = "ЦАО",
            AddressText = "Тверская, 1",
            PropertyType = "Office",
            Floor = "3",
            FloorsTotal = 10,
            DealType = "Rent",
            ListingStatus = "Active",
            PriceMinor = 25000000,
            CurrencyCode = "RUB",
            AreaHundredthsSqm = 12500,
            FirstSeenUtc = now,
            LastSeenUtc = now,
            CreatedUtc = now,
            UpdatedUtc = now
        });
        db.PropertyLeads.Add(new PropertyLead
        {
            SourceId = source.Id,
            ExternalRecordId = "direct-1",
            SourceUrl = "https://example.test/building/1",
            DisplayName = "Бизнес-центр у метро",
            Region = "Москва",
            City = "Москва",
            District = "САО",
            AddressText = "Ленинградский проспект, 10",
            PropertyType = "BusinessCenter",
            ApproxAreaHundredthsSqm = 50000,
            DiscoveryStatus = "New",
            FirstSeenUtc = now,
            LastSeenUtc = now,
            CreatedUtc = now,
            UpdatedUtc = now
        });
        await db.SaveChangesAsync();

        var listing = await db.Listings.SingleAsync();
        var listingContact = new Contact
        {
            DisplayName = "Контакт объявления",
            ContactType = "Company",
            CreatedUtc = now,
            UpdatedUtc = now
        };
        db.Contacts.Add(listingContact);
        await db.SaveChangesAsync();
        db.ContactListings.Add(new ContactListing
        {
            ContactId = listingContact.Id,
            ListingId = listing.Id,
            RelationshipType = "Advertiser",
            Status = "Active",
            CreatedUtc = now,
            UpdatedUtc = now
        });
        await db.SaveChangesAsync();

        var service = new UnifiedPropertySearchService(db);
        var all = await service.SearchAsync(new UnifiedPropertySearchFilter());
        var withContact = await service.SearchAsync(new UnifiedPropertySearchFilter { HasContact = true });
        var offices = await service.SearchAsync(new UnifiedPropertySearchFilter
        {
            City = "Москва",
            AddressText = "Тверская",
            PropertyType = "Office",
            DealType = "Rent",
            MinPriceMinor = 20000000,
            MaxAreaHundredthsSqm = 15000
        });

        Assert.Equal(2, all.TotalCount);
        Assert.Equal(2, all.Items.Count);
        Assert.Single(withContact.Items);
        Assert.Equal("Listing", withContact.Items[0].ResultKind);
        Assert.Contains(all.Items, x => x.ResultKind == "Listing" &&
            x.SourceUrl == "https://example.test/listing/1");
        Assert.Contains(all.Items, x => x.ResultKind == "PropertyLead" &&
            x.SourceUrl == "https://example.test/building/1");
        Assert.All(all.Items, x => Assert.Equal("Тестовый источник", x.SourceName));
        Assert.Single(offices.Items);
        Assert.Equal("Listing", offices.Items[0].ResultKind);
        Assert.Equal(25000000, offices.Items[0].PriceMinor);
        Assert.Equal("Тверская, 1", offices.Items[0].AddressText);
        Assert.Equal("3", offices.Items[0].Floor);
        Assert.Equal(10, offices.Items[0].FloorsTotal);
    }

    [Fact]
    public async Task AppliesSourceContactAndPaginationFilters()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var now = DateTimeOffset.UtcNow;
        var source = new Source
        {
            Code = "source-a",
            DisplayName = "Источник А",
            AdapterKind = "Test",
            SourceCategory = "Listings",
            CreatedUtc = now,
            UpdatedUtc = now
        };
        db.Sources.Add(source);
        await db.SaveChangesAsync();

        for (var index = 1; index <= 3; index++)
        {
            db.Listings.Add(new Listing
            {
                SourceId = source.Id,
                ExternalId = $"listing-{index}",
                SourceUrl = $"https://example.test/listing/{index}",
                Title = $"Помещение {index}",
                City = "Москва",
                PropertyType = "Retail",
                DealType = "Rent",
                ListingStatus = "Active",
                FirstSeenUtc = now.AddMinutes(index),
                LastSeenUtc = now.AddMinutes(index),
                CreatedUtc = now,
                UpdatedUtc = now
            });
        }
        await db.SaveChangesAsync();

        var service = new UnifiedPropertySearchService(db);
        var page = await service.SearchAsync(new UnifiedPropertySearchFilter
        {
            SourceId = source.Id,
            HasContact = false,
            Page = 2,
            PageSize = 1
        });

        Assert.Equal(3, page.TotalCount);
        Assert.Single(page.Items);
        Assert.Equal(2, page.Page);
        Assert.Equal(1, page.PageSize);
    }
}
