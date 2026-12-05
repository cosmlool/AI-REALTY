using System.Globalization;
using AIRealty.Application.Contracts;
using Microsoft.Extensions.Logging;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace AIRealty.Desktop;

public sealed record WindowsNotificationActivation(long DealRequestId, long OfferId);

public sealed class NotificationActivationRouter
{
    public event Action<WindowsNotificationActivation>? Activated;
    internal void Publish(WindowsNotificationActivation activation) => Activated?.Invoke(activation);
}

public interface IWindowsAppNotificationSender
{
    bool TrySend(DesktopNotificationCandidate notification);
    bool TrySend(string title, string body);
}

public sealed class WindowsAppNotificationSender : IWindowsAppNotificationSender, IDisposable
{
    private readonly ILogger<WindowsAppNotificationSender> _logger;
    private readonly NotificationActivationRouter _activationRouter;
    private bool _initialized;
    private bool _available;

    public WindowsAppNotificationSender(
        ILogger<WindowsAppNotificationSender> logger,
        NotificationActivationRouter activationRouter)
    {
        _logger = logger;
        _activationRouter = activationRouter;
        Initialize();
    }

    private void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        try
        {
            // Subscribe before Register so both running and COM-launched instances receive activation.
            AppNotificationManager.Default.NotificationInvoked += OnNotificationInvoked;
            AppNotificationManager.Default.Register();
            _available = true;
            _logger.LogInformation("Windows app notifications registered.");
        }
        catch (Exception exception)
        {
            _available = false;
            _logger.LogError(exception, "Windows app notifications could not be registered.");
        }
    }

    private void OnNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        try
        {
            var values = args.Argument.Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Split('=', 2))
                .Where(parts => parts.Length == 2)
                .ToDictionary(
                    parts => Uri.UnescapeDataString(parts[0]),
                    parts => Uri.UnescapeDataString(parts[1]),
                    StringComparer.OrdinalIgnoreCase);

            if (!values.TryGetValue("action", out var action) || action != "open-offer" ||
                !values.TryGetValue("requestId", out var requestText) ||
                !long.TryParse(requestText, NumberStyles.None, CultureInfo.InvariantCulture, out var requestId) ||
                requestId <= 0 ||
                !values.TryGetValue("offerId", out var offerText) ||
                !long.TryParse(offerText, NumberStyles.None, CultureInfo.InvariantCulture, out var offerId) ||
                offerId <= 0)
            {
                _logger.LogWarning("Ignored a Windows notification activation with invalid arguments.");
                return;
            }

            _activationRouter.Publish(new WindowsNotificationActivation(requestId, offerId));
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to process Windows notification activation.");
        }
    }

    public bool TrySend(DesktopNotificationCandidate notification)
    {
        if (!_initialized) Initialize();
        if (!_available) return false;

        try
        {
            var toast = new AppNotificationBuilder()
                .AddArgument("action", "open-offer")
                .AddArgument("requestId", notification.DealRequestId.ToString(CultureInfo.InvariantCulture))
                .AddArgument("offerId", notification.OfferId.ToString(CultureInfo.InvariantCulture))
                .AddText(notification.Title)
                .AddText(notification.Body)
                .BuildNotification();
            return TryShow(toast);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to build a Windows app notification.");
            return false;
        }
    }

    public bool TrySend(string title, string body)
    {
        if (!_initialized) Initialize();
        if (!_available) return false;

        try
        {
            return TryShow(new AppNotificationBuilder()
                .AddText(title)
                .AddText(body)
                .BuildNotification());
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to build a Windows test notification.");
            return false;
        }
    }

    private bool TryShow(AppNotification notification)
    {
        try
        {
            AppNotificationManager.Default.Show(notification);
            return true;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to show a Windows app notification.");
            return false;
        }
    }

    public void Dispose()
    {
        if (!_available) return;
        try
        {
            AppNotificationManager.Default.NotificationInvoked -= OnNotificationInvoked;
            AppNotificationManager.Default.Unregister();
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to unregister Windows app notifications.");
        }
    }
}
