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

    [Fact]
    public async Task SchedulesViewingAndTracksReminderAndAddress()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var (request, listing, _) = await SeedAsync(db);
        var service = new DealRequestOfferService(db);
        var offerId = await service.SaveAsync(request.Id, "Listing", listing.Id);
        await service.ChangeStatusAsync(offerId, "Proposed");

        var viewing = DateTimeOffset.UtcNow.AddDays(2);
        var reminder = viewing.AddDays(-1);
        await service.ScheduleViewingAsync(offerId, viewing, "Москва, ул. Тестовая, 10", reminder);

        var offer = Assert.Single(await service.GetOffersAsync(request.Id));
        Assert.Equal("ViewingScheduled", offer.Status);
        Assert.NotNull(offer.ViewingUtc);
        Assert.InRange(Math.Abs((offer.ViewingUtc!.Value - viewing).TotalSeconds), 0, 2);
        Assert.Equal("Москва, ул. Тестовая, 10", offer.ViewingAddress);
        Assert.NotNull(offer.ReminderUtc);

        var queue = Assert.Single(await service.GetActionQueueAsync());
        Assert.Equal(offerId, queue.OfferId);
        Assert.Equal("Офис для клиента", queue.RequestTitle);
        Assert.Equal("Клиент", queue.ClientName);
        Assert.Equal("Провести просмотр", queue.NextActionText);
        Assert.Empty(await service.GetActionQueueAsync("Rejected"));
        Assert.Empty(await service.GetActionQueueAsync(overdueOnly: true));
        Assert.Contains(await service.GetHistoryAsync(offerId), x => x.ActivityType == "ViewingScheduled");
    }

    [Fact]
    public async Task TracksOverdueNextActionAndCompletion()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var (request, listing, _) = await SeedAsync(db);
        var service = new DealRequestOfferService(db);
        var offerId = await service.SaveAsync(request.Id, "Listing", listing.Id);

        await service.SetNextActionAsync(offerId, "Позвонить клиенту", DateTimeOffset.UtcNow.AddMinutes(-5));
        var overdue = Assert.Single(await service.GetActionQueueAsync(overdueOnly: true));
        Assert.Equal("Позвонить клиенту", overdue.NextActionText);

        await service.CompleteNextActionAsync(offerId, "Клиент ответил, ждём документы");
        Assert.Empty(await service.GetActionQueueAsync(overdueOnly: true));
        var history = await service.GetHistoryAsync(offerId);
        Assert.Contains(history, x => x.ActivityType == "NextActionSet");
        var completed = Assert.Single(history, x => x.ActivityType == "NextActionCompleted");
        Assert.Contains("Клиент ответил", completed.Note);
        var offer = Assert.Single(await service.GetOffersAsync(request.Id));
        Assert.Null(offer.NextActionText);
        Assert.NotNull(offer.NextActionCompletedUtc);
    }

    [Fact]
    public async Task RejectsInvalidViewingTimesAndClosedOfferActions()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var (request, listing, _) = await SeedAsync(db);
        var service = new DealRequestOfferService(db);
        var offerId = await service.SaveAsync(request.Id, "Listing", listing.Id);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ScheduleViewingAsync(offerId, DateTimeOffset.UtcNow.AddDays(1), null, null));
        await service.ChangeStatusAsync(offerId, "Proposed");
        var viewing = DateTimeOffset.UtcNow.AddDays(1);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.ScheduleViewingAsync(offerId, DateTimeOffset.UtcNow.AddMinutes(-1), null, null));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.ScheduleViewingAsync(offerId, viewing, null, viewing.AddMinutes(1)));
        await service.ChangeStatusAsync(offerId, "Rejected");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SetNextActionAsync(offerId, "Позвонить", DateTimeOffset.UtcNow.AddDays(1)));
    }

    [Fact]
    public async Task CalendarReturnsViewingsRemindersAndPendingTasksWithinHalfOpenRange()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var (request, listing, _) = await SeedAsync(db);
        var service = new DealRequestOfferService(db);
        var offerId = await service.SaveAsync(request.Id, "Listing", listing.Id);
        await service.ChangeStatusAsync(offerId, "Proposed");

        var start = DateTimeOffset.UtcNow.AddDays(1);
        var viewing = start.AddHours(3);
        var reminder = start.AddHours(2);
        var taskDue = start.AddHours(4);
        await service.ScheduleViewingAsync(offerId, viewing, "Москва, Тестовая улица, 1", reminder);
        var scheduledEvents = await service.GetCalendarAsync(start, start.AddDays(1));
        Assert.Equal(new[] { "Reminder", "Viewing" }, scheduledEvents.Select(x => x.EventType));
        await service.SetNextActionAsync(offerId, "Подтвердить просмотр", taskDue);

        var events = await service.GetCalendarAsync(start, start.AddDays(1));
        Assert.Equal(new[] { "Reminder", "Viewing", "Task" }, events.Select(x => x.EventType));
        Assert.All(events, x => Assert.Equal(offerId, x.OfferId));
        Assert.All(events, x => Assert.Equal(request.Id, x.DealRequestId));
        Assert.Equal("Офис для клиента", events[0].RequestTitle);
        Assert.Equal("Подтвердить просмотр", events[2].Title);
        Assert.Equal("Москва, Тестовая улица, 1", events[1].Address);
        Assert.Empty(await service.GetCalendarAsync(start.AddDays(1), start.AddDays(2)));
        await Assert.ThrowsAsync<ArgumentException>(() => service.GetCalendarAsync(start, start));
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
