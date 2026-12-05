using AIRealty.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AIRealty.Desktop;

public sealed class DesktopNotificationBackgroundService(
    IServiceScopeFactory scopeFactory,
    IWindowsAppNotificationSender notificationSender,
    ILogger<DesktopNotificationBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await DispatchDueNotificationsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Notification dispatch cycle failed.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task DispatchDueNotificationsAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IDesktopNotificationService>();
        var now = DateTimeOffset.UtcNow;
        var due = await service.GetDueNotificationsAsync(now, cancellationToken);

        foreach (var notification in due)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!notificationSender.TrySend(notification.Title, notification.Body))
                break;

            await service.MarkDeliveredAsync(notification, DateTimeOffset.UtcNow, cancellationToken);
            logger.LogInformation(
                "Delivered desktop notification {NotificationType} for offer {OfferId}.",
                notification.NotificationType, notification.OfferId);
        }
    }
}
