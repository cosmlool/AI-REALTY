using System;
using System.IO;
using System.Windows;
using WpfApplication = System.Windows.Application;
using AIRealty.Infrastructure;
using AIRealty.Integrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AIRealty.Desktop;

public partial class App : WpfApplication
{
    private IHost? _host;
    private IServiceScope? _windowScope;
    private WindowsNotificationActivation? _pendingActivation;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var dataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AI-REALTY");
        Directory.CreateDirectory(dataDirectory);
        var databasePath = Path.Combine(dataDirectory, "ai-realty.db");

        _host = Host.CreateDefaultBuilder()
            .ConfigureServices(services =>
            {
                services.AddInfrastructure($"Data Source={databasePath}");
                services.AddIntegrations();
                services.AddScoped<MainWindow>();
                services.AddScoped<WorkspaceSectionWindow>();
                services.AddScoped<DealRequestsWindow>();
                services.AddScoped<CalendarWindow>();
                services.AddScoped<NotificationSettingsWindow>();
                services.AddSingleton<NotificationActivationRouter>();
                services.AddSingleton<IWindowsAppNotificationSender, WindowsAppNotificationSender>();
                services.AddHostedService<DesktopNotificationBackgroundService>();
                services.AddHostedService<TorgiPublicFeedSyncHostedService>();
            })
            .Build();

        var activationRouter = _host.Services.GetRequiredService<NotificationActivationRouter>();
        activationRouter.Activated += NotificationActivationRouter_Activated;

        // Resolving the sender subscribes to NotificationInvoked before Register().
        _ = _host.Services.GetRequiredService<IWindowsAppNotificationSender>();
        await _host.StartAsync();

        _windowScope = _host.Services.CreateScope();
        var window = _windowScope.ServiceProvider.GetRequiredService<MainWindow>();
        MainWindow = window;
        window.Show();

        if (_pendingActivation is { } pending)
        {
            _pendingActivation = null;
            RouteNotificationActivation(pending);
        }
    }

    private void NotificationActivationRouter_Activated(WindowsNotificationActivation activation)
    {
        Dispatcher.BeginInvoke(new Action(() => RouteNotificationActivation(activation)));
    }

    private void RouteNotificationActivation(WindowsNotificationActivation activation)
    {
        if (MainWindow is not MainWindow mainWindow)
        {
            _pendingActivation = activation;
            return;
        }

        mainWindow.OpenDealRequestOffer(activation.DealRequestId, activation.OfferId);
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            var activationRouter = _host.Services.GetRequiredService<NotificationActivationRouter>();
            activationRouter.Activated -= NotificationActivationRouter_Activated;
            await _host.StopAsync();
            _windowScope?.Dispose();
            _host.Dispose();
        }

        base.OnExit(e);
    }
}
