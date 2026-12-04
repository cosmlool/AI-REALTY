using AIRealty.Application.Services;
using AIRealty.Domain.Entities;
using AIRealty.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AIRealty.Infrastructure.Tests;

public sealed class DealRequestOfferServiceTests
{
    [Fact]
    public async Task SavesListingOnceAndTracksStatusAndNotes()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var (request, listing, _) = await SeedAsync(db);
        var service = new DealRequestOfferService(db);

        var firstId = await service.SaveAsync(request.Id, "Listing", listing.Id);
        var duplicateId = await service.SaveAsync(request.Id, "Listing", listing.Id);
        Assert.Equal(firstId, duplicateId);

        await service.ChangeStatusAsync(firstId, "Proposed", "Отправлено клиенту");
        await service.ChangeStatusAsync(firstId, "Contacted", "Обсудили условия");
        await service.AddNoteAsync(firstId, "Ждём обратную связь");

        var offer = Assert.Single(await service.GetOffersAsync(request.Id));
        Assert.Equal("Contacted", offer.Status);
        Assert.Equal("Listing", offer.ResultKind);
        Assert.Equal(listing.Id, offer.RecordId);
        Assert.Equal("https://example.test/office", offer.SourceUrl);
        Assert.NotNull(offer.ProposedUtc);

        var history = await service.GetHistoryAsync(firstId);
        Assert.Equal(new[] { "Saved", "StatusChanged", "StatusChanged", "Note" },
            history.Select(x => x.ActivityType));
        Assert.Equal("New", history[1].PreviousStatus);
        Assert.Equal("Proposed", history[1].NewStatus);
        Assert.Equal("Ждём обратную связь", history[3].Note);
    }

    [Fact]
    public async Task KeepsPropertyLeadDistinctAndRejectsInvalidStatusTransitions()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var (request, _, lead) = await SeedAsync(db);
        var service = new DealRequestOfferService(db);

        var offerId = await service.SaveAsync(request.Id, "PropertyLead", lead.Id);
        var offer = Assert.Single(await service.GetOffersAsync(request.Id));
        Assert.Equal("PropertyLead", offer.ResultKind);
        Assert.Equal(lead.Id, offer.RecordId);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ChangeStatusAsync(offerId, "Deal"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.ChangeStatusAsync(offerId, "Unknown"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.AddNoteAsync(offerId, "  "));

        await service.ChangeStatusAsync(offerId, "Rejected");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ChangeStatusAsync(offerId, "Contacted"));
        await service.ChangeStatusAsync(offerId, "Proposed");
        Assert.Equal("Proposed", (await service.GetOffersAsync(request.Id)).Single().Status);
    }

    [Fact]
    public async Task RejectsMissingRequestOrRecordAndDoesNotCreatePartialOffer()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var (request, _, _) = await SeedAsync(db);
        var service = new DealRequestOfferService(db);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SaveAsync(request.Id, "Listing", 999999));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SaveAsync(999999, "Listing", 1));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SaveAsync(request.Id, "Property", 1));
        Assert.Empty(await db.DealRequestOffers.ToListAsync());
        Assert.Empty(await db.DealRequestOfferActivities.ToListAsync());
    }

    private static async Task<(DealRequest Request, Listing Listing, PropertyLead Lead)> SeedAsync(AppDbContext db)
    {
        var now = DateTimeOffset.UtcNow;
        var source = new Source
        {
            Code = "offer-test",
            DisplayName = "Тестовый источник",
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
            Title = "Офис для клиента",
            DealType = "Rent",
            Status = "Active",
            CreatedUtc = now,
            UpdatedUtc = now
        };
        var listing = new Listing
        {
            SourceId = source.Id,
            ExternalId = "listing-1",
            SourceUrl = "https://example.test/office",
            Title = "Офис",
            ListingStatus = "Active",
            FirstSeenUtc = now,
            LastSeenUtc = now,
            CreatedUtc = now,
            UpdatedUtc = now
        };
        var lead = new PropertyLead
        {
            SourceId = source.Id,
            ExternalRecordId = "lead-1",
            SourceUrl = "https://example.test/direct",
            DisplayName = "Объект без объявления",
            DiscoveryStatus = "New",
            FirstSeenUtc = now,
            LastSeenUtc = now,
            CreatedUtc = now,
            UpdatedUtc = now
        };
        db.AddRange(request, listing, lead);
        await db.SaveChangesAsync();
        return (request, listing, lead);
    }
}
