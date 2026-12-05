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
                services.AddScoped<DealRequestsWindow>();
                services.AddScoped<CalendarWindow>();
                services.AddScoped<NotificationSettingsWindow>();
                services.AddSingleton<IWindowsAppNotificationSender, WindowsAppNotificationSender>();
                services.AddHostedService<DesktopNotificationBackgroundService>();
            })
            .Build();

        _ = _host.Services.GetRequiredService<IWindowsAppNotificationSender>();
        await _host.StartAsync();
        _windowScope = _host.Services.CreateScope();
        var window = _windowScope.ServiceProvider.GetRequiredService<MainWindow>();
        MainWindow = window;
        window.Show();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            await _host.StopAsync();
            _windowScope?.Dispose();
            _host.Dispose();
        }

        base.OnExit(e);
    }
}
