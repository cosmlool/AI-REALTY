using Microsoft.Extensions.Logging;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace AIRealty.Desktop;

public interface IWindowsAppNotificationSender
{
    bool TrySend(string title, string body);
}

public sealed class WindowsAppNotificationSender : IWindowsAppNotificationSender, IDisposable
{
    private readonly ILogger<WindowsAppNotificationSender> _logger;
    private bool _initialized;
    private bool _available;

    public WindowsAppNotificationSender(ILogger<WindowsAppNotificationSender> logger)
    {
        _logger = logger;
        Initialize();
    }

    private void Initialize()
    {
        if (_initialized)
            return;

        _initialized = true;
        try
        {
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

    public bool TrySend(string title, string body)
    {
        if (!_initialized)
            Initialize();
        if (!_available)
            return false;

        try
        {
            var notification = new AppNotificationBuilder()
                .AddText(title)
                .AddText(body)
                .BuildNotification();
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
        if (!_available)
            return;

        try
        {
            AppNotificationManager.Default.Unregister();
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to unregister Windows app notifications.");
        }
    }
}
