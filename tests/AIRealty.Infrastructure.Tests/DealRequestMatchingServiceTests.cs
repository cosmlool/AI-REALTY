using AIRealty.Application.Contracts;
using AIRealty.Application.Services;
using AIRealty.Domain.Entities;
using AIRealty.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AIRealty.Infrastructure.Tests;

public sealed class DealRequestMatchingServiceTests
{
    [Fact]
    public async Task RanksExactListingAndKeepsIncompleteDirectLeadWithMissingCriteria()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var now = DateTimeOffset.UtcNow;
        var source = new Source
        {
            Code = "matching-source",
            DisplayName = "Источник объектов",
            AdapterKind = "Test",
            SourceCategory = "Listings",
            CreatedUtc = now,
            UpdatedUtc = now
        };
        var client = new Contact
        {
            DisplayName = "Клиент",
            ContactType = "Company",
            CreatedUtc = now,
            UpdatedUtc = now
        };
        db.AddRange(source, client);
        await db.SaveChangesAsync();

        var request = new DealRequest
        {
            ContactId = client.Id,
            Title = "Офис в центре",
            DealType = "Rent",
            PropertyType = "Office",
            BudgetMinMinor = 20_000_000,
            BudgetMaxMinor = 30_000_000,
            CurrencyCode = "RUB",
            PricePeriod = "Month",
            AreaMinHundredthsSqm = 10_000,
            AreaMaxHundredthsSqm = 15_000,
            Status = "Active",
            CreatedUtc = now,
            UpdatedUtc = now
        };
        db.DealRequests.Add(request);
        await db.SaveChangesAsync();

        db.DealRequestLocations.Add(new DealRequestLocation
        {
            DealRequestId = request.Id,
            MatchMode = "Include",
            City = "Москва",
            District = "ЦАО",
            CreatedUtc = now
        });

        db.Listings.AddRange(
            new Listing
            {
                SourceId = source.Id,
                ExternalId = "good",
                SourceUrl = "https://example.test/good",
                Title = "Офис на Тверской",
                City = "Москва",
                District = "ЦАО",
                AddressText = "Тверская, 1",
                PropertyType = "Office",
                DealType = "Rent",
                PriceMinor = 25_000_000,
                CurrencyCode = "RUB",
                PricePeriod = "Month",
                AreaHundredthsSqm = 12_000,
                ListingStatus = "Active",
                FirstSeenUtc = now,
                LastSeenUtc = now,
                CreatedUtc = now,
                UpdatedUtc = now
            },
            new Listing
            {
                SourceId = source.Id,
                ExternalId = "unknown-currency",
                SourceUrl = "https://example.test/unknown-currency",
                Title = "Офис с неуказанной валютой",
                City = "Москва",
                District = "ЦАО",
                AddressText = "Тверская, 2",
                PropertyType = "Office",
                DealType = "Rent",
                PriceMinor = 50_000_000,
                CurrencyCode = null,
                PricePeriod = null,
                AreaHundredthsSqm = 12_000,
                ListingStatus = "Active",
                FirstSeenUtc = now,
                LastSeenUtc = now,
                CreatedUtc = now,
                UpdatedUtc = now
            },
            new Listing
            {
                SourceId = source.Id,
                ExternalId = "too-expensive",
                SourceUrl = "https://example.test/expensive",
                Title = "Дорогой офис",
                City = "Москва",
                District = "ЦАО",
                PropertyType = "Office",
                DealType = "Rent",
                PriceMinor = 50_000_000,
                CurrencyCode = "RUB",
                PricePeriod = "Month",
                AreaHundredthsSqm = 12_000,
                ListingStatus = "Active",
                FirstSeenUtc = now,
                LastSeenUtc = now,
                CreatedUtc = now,
                UpdatedUtc = now
            });

        db.PropertyLeads.Add(new PropertyLead
        {
            SourceId = source.Id,
            ExternalRecordId = "direct",
            SourceUrl = "https://example.test/direct",
            DisplayName = "Бизнес-центр",
            City = "Москва",
            District = "ЦАО",
            PropertyType = "Office",
            ApproxAreaHundredthsSqm = 12_000,
            DiscoveryStatus = "New",
            FirstSeenUtc = now,
            LastSeenUtc = now,
            CreatedUtc = now,
            UpdatedUtc = now
        });
        await db.SaveChangesAsync();

        var service = new DealRequestMatchingService(db);
        var result = await service.MatchAsync(request.Id);

        Assert.Equal(3, result.TotalCount);
        Assert.Equal("Listing", result.Items[0].ResultKind);
        Assert.Equal(1000, result.Items[0].Score);
        Assert.Equal("https://example.test/good", result.Items[0].SourceUrl);

        var unknownCurrency = Assert.Single(result.Items, x => x.SourceUrl == "https://example.test/unknown-currency");
        Assert.Equal(850, unknownCurrency.Score);
        Assert.Contains("Валюта цены отсутствует или не совпадает с валютой заявки", unknownCurrency.MissingCriteria);

        var directLead = Assert.Single(result.Items, x => x.ResultKind == "PropertyLead");
        Assert.Equal(650, directLead.Score);
        Assert.Contains("Не указан тип сделки", directLead.MissingCriteria);
        Assert.Contains("Не указана цена", directLead.MissingCriteria);
    }

    [Fact]
    public async Task ExcludeLocationAndMinimumScoreAreApplied()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var now = DateTimeOffset.UtcNow;
        var source = new Source
        {
            Code = "exclude-source",
            DisplayName = "Источник",
            AdapterKind = "Test",
            SourceCategory = "Listings",
            CreatedUtc = now,
            UpdatedUtc = now
        };
        var client = new Contact
        {
            DisplayName = "Клиент",
            ContactType = "Company",
            CreatedUtc = now,
            UpdatedUtc = now
        };
        db.AddRange(source, client);
        await db.SaveChangesAsync();

        var request = new DealRequest
        {
            ContactId = client.Id,
            Title = "Торговое помещение",
            DealType = "Lease",
            PropertyType = "Retail",
            Status = "Active",
            CreatedUtc = now,
            UpdatedUtc = now
        };
        db.DealRequests.Add(request);
        await db.SaveChangesAsync();

        db.DealRequestLocations.Add(new DealRequestLocation
        {
            DealRequestId = request.Id,
            MatchMode = "Exclude",
            District = "ЦАО",
            CreatedUtc = now
        });
        db.Listings.Add(new Listing
        {
            SourceId = source.Id,
            ExternalId = "excluded",
            SourceUrl = "https://example.test/excluded",
            Title = "Помещение в ЦАО",
            City = "Москва",
            District = "ЦАО",
            PropertyType = "Retail",
            DealType = "Lease",
            ListingStatus = "Active",
            FirstSeenUtc = now,
            LastSeenUtc = now,
            CreatedUtc = now,
            UpdatedUtc = now
        });
        db.Listings.Add(new Listing
        {
            SourceId = source.Id,
            ExternalId = "included",
            SourceUrl = "https://example.test/included",
            Title = "Помещение в САО",
            City = "Москва",
            District = "САО",
            PropertyType = "Retail",
            DealType = "Lease",
            ListingStatus = "Active",
            FirstSeenUtc = now,
            LastSeenUtc = now,
            CreatedUtc = now,
            UpdatedUtc = now
        });
        await db.SaveChangesAsync();

        var service = new DealRequestMatchingService(db);
        var result = await service.MatchAsync(request.Id, new DealRequestMatchFilter { MinimumScore = 1000 });

        var match = Assert.Single(result.Items);
        Assert.Equal("https://example.test/included", match.SourceUrl);
        Assert.Equal(1000, match.Score);
    }
}
