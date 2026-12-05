using AIRealty.Application.Contracts;
using AIRealty.Application.Services;
using AIRealty.Domain.Entities;
using AIRealty.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AIRealty.Infrastructure.Tests;

public sealed class DesktopNotificationServiceTests
{
    [Fact]
    public async Task PreferencesDefaultToEnabledAndCanBePersisted()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var service = new DesktopNotificationService(db);

        Assert.Equal(new DesktopNotificationPreferences(true, true, true),
            await service.GetPreferencesAsync());

        var changed = new DesktopNotificationPreferences(false, true, false);
        await service.UpdatePreferencesAsync(changed);

        Assert.Equal(changed, await service.GetPreferencesAsync());
        Assert.Equal(1, await db.DesktopNotificationSettings.CountAsync());
    }

    [Fact]
    public async Task DueViewingAndTaskNotificationsAreReturnedOnlyOnceAfterDelivery()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var (request, listing) = await SeedAsync(db);
        var offers = new DealRequestOfferService(db);
        var offerId = await offers.SaveAsync(request.Id, "Listing", listing.Id);
        await offers.ChangeStatusAsync(offerId, "Proposed");

        var now = DateTimeOffset.UtcNow;
        var viewing = now.AddHours(1);
        await offers.ScheduleViewingAsync(offerId, viewing, "Москва, Тестовая улица, 1", now.AddMinutes(-1));
        await offers.SetNextActionAsync(offerId, "Позвонить клиенту", now.AddMinutes(-5));

        var service = new DesktopNotificationService(db);
        var due = await service.GetDueNotificationsAsync(now);

        Assert.Equal(new[] { "TaskDeadline", "ViewingReminder" }, due.Select(x => x.NotificationType));
        Assert.All(due, notification => Assert.Equal(request.Id, notification.DealRequestId));
        Assert.Contains(due, x => x.Title == "Скоро просмотр объекта" &&
            x.Body.Contains("Москва, Тестовая улица, 1"));
        Assert.Contains(due, x => x.Title == "Срок задачи по клиенту" &&
            x.Body.Contains("Позвонить клиенту"));

        await service.UpdatePreferencesAsync(new DesktopNotificationPreferences(true, false, true));
        var taskOnly = Assert.Single(await service.GetDueNotificationsAsync(now));
        Assert.Equal("TaskDeadline", taskOnly.NotificationType);
        await service.UpdatePreferencesAsync(new DesktopNotificationPreferences(true, true, true));

        foreach (var notification in due)
            await service.MarkDeliveredAsync(notification, now);

        Assert.Empty(await service.GetDueNotificationsAsync(now));
        Assert.Equal(2, await db.DesktopNotificationDeliveries.CountAsync());
    }

    [Fact]
    public async Task DisabledPreferencesAndCompletedTasksDoNotProduceNotifications()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var (request, listing) = await SeedAsync(db);
        var offers = new DealRequestOfferService(db);
        var offerId = await offers.SaveAsync(request.Id, "Listing", listing.Id);
        await offers.ChangeStatusAsync(offerId, "Proposed");
        await offers.SetNextActionAsync(offerId, "Позвонить клиенту", DateTimeOffset.UtcNow.AddMinutes(-1));
        await offers.CompleteNextActionAsync(offerId);

        var service = new DesktopNotificationService(db);
        var now = DateTimeOffset.UtcNow;
        Assert.Empty(await service.GetDueNotificationsAsync(now));

        await service.UpdatePreferencesAsync(new DesktopNotificationPreferences(false, true, true));
        Assert.Empty(await service.GetDueNotificationsAsync(now));
    }

    private static async Task<(DealRequest Request, Listing Listing)> SeedAsync(AppDbContext db)
    {
        var now = DateTimeOffset.UtcNow;
        var source = new Source
        {
            Code = "desktop-notification-test",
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
            ExternalId = "listing-notification",
            SourceUrl = "https://example.test/office",
            Title = "Офис",
            ListingStatus = "Active",
            FirstSeenUtc = now,
            LastSeenUtc = now,
            CreatedUtc = now,
            UpdatedUtc = now
        };
        db.AddRange(request, listing);
        await db.SaveChangesAsync();
        return (request, listing);
    }
}
