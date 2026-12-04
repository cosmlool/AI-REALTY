using AIRealty.Application.Contracts;
using AIRealty.Application.Services;
using AIRealty.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AIRealty.Infrastructure.Tests;

public sealed class DealRequestWorkspaceServiceTests
{
    [Fact]
    public async Task CreatesClientRequestAndLocationAndReturnsThemInWorkspace()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var service = new DealRequestWorkspaceService(db);
        var client = await service.CreateClientAsync(new ContactCreateInput(
            "Иван Петров", "ООО Ромашка", "+7 (999) 123-45-67", "ivan@example.test", "Person"));

        Assert.True(client.Id > 0);
        Assert.Equal("79991234567", (await db.Contacts.SingleAsync()).NormalizedPhone);
        Assert.Equal("IVAN@EXAMPLE.TEST", (await db.Contacts.SingleAsync()).NormalizedEmail);

        var requestId = await service.CreateRequestAsync(new DealRequestCreateInput(
            client.Id,
            "Офис для компании",
            "Rent",
            "Office",
            10_000_000,
            20_000_000,
            "RUB",
            "Month",
            5_000,
            10_000,
            "Первая линия",
            "Include",
            "Москва",
            "Москва",
            "ЦАО",
            "Тверская"));

        var requests = await service.GetRequestsAsync();
        var request = Assert.Single(requests);
        Assert.Equal(requestId, request.Id);
        Assert.Equal("Офис для компании", request.Title);
        Assert.Equal("Иван Петров", request.ClientName);

        var location = await db.DealRequestLocations.SingleAsync();
        Assert.Equal("Include", location.MatchMode);
        Assert.Equal("Москва", location.City);
        Assert.Equal("ЦАО", location.District);
        Assert.Equal("Тверская", location.AddressText);
    }

    [Fact]
    public async Task CreatesMultipleIncludeAndExcludeLocationZones()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var now = DateTimeOffset.UtcNow;
        var client = new AIRealty.Domain.Entities.Contact
        {
            DisplayName = "Клиент",
            ContactType = "Company",
            CreatedUtc = now,
            UpdatedUtc = now
        };
        db.Contacts.Add(client);
        await db.SaveChangesAsync();

        var service = new DealRequestWorkspaceService(db);
        var requestId = await service.CreateRequestAsync(new DealRequestCreateInput(
            client.Id, "Офис Москва и Химки", "Rent", "Office",
            null, null, "RUB", "Month", null, null, null,
            null, null, null, null, null,
            [
                new DealRequestLocationInput("Include", "Москва", "Москва", null, null),
                new DealRequestLocationInput("Include", "Московская область", "Химки", null, null),
                new DealRequestLocationInput("Exclude", null, null, "ЦАО", null)
            ]));

        var locations = await db.DealRequestLocations
            .Where(x => x.DealRequestId == requestId)
            .OrderBy(x => x.Id)
            .ToListAsync();

        Assert.Equal(3, locations.Count);
        Assert.Equal(new[] { "Include", "Include", "Exclude" }, locations.Select(x => x.MatchMode));
        Assert.Equal("Химки", locations[1].City);
    }

    [Fact]
    public async Task RejectsInvalidBudgetAndAreaRanges()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var now = DateTimeOffset.UtcNow;
        var contact = new AIRealty.Domain.Entities.Contact
        {
            DisplayName = "Клиент",
            ContactType = "Company",
            CreatedUtc = now,
            UpdatedUtc = now
        };
        db.Contacts.Add(contact);
        await db.SaveChangesAsync();

        var service = new DealRequestWorkspaceService(db);
        var input = new DealRequestCreateInput(
            contact.Id, "Заявка", "Rent", "Office",
            20_000, 10_000, "RUB", "Month",
            null, null, null, null, null, null, null, null);

        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateRequestAsync(input));
        Assert.Empty(await db.DealRequests.ToListAsync());
    }
}
