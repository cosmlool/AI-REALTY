using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace AIRealty.Desktop;

public sealed record MapPoint(
    long RecordId,
    string ResultKind,
    string Title,
    string? City,
    string? Address,
    string? Source,
    string? SourceUrl,
    double Latitude,
    double Longitude);

public partial class MapWindow : Window
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Default
    };

    private readonly IReadOnlyList<MapPoint> _points;
    private bool _pointsSent;

    public MapWindow(IReadOnlyList<MapPoint> points)
    {
        _points = points;
        InitializeComponent();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await MapBrowser.EnsureCoreWebView2Async();
            var core = MapBrowser.CoreWebView2;
            core.Settings.UserAgent = "AI-REALTY/1.0 (Windows desktop application)";
            core.SetVirtualHostNameToFolderMapping(
                "ai-realty.local",
                AppContext.BaseDirectory,
                CoreWebView2HostResourceAccessKind.Allow);
            core.NewWindowRequested += CoreWebView2_NewWindowRequested;
            MapBrowser.NavigationCompleted += MapBrowser_NavigationCompleted;
            core.Navigate("https://ai-realty.local/map.html");
        }
        catch (Exception exception)
        {
            MapStatusTextBlock.Text =
                $"Не удалось запустить карту. Проверьте наличие Microsoft Edge WebView2 Runtime и подключение к интернету. Подробности: {exception.Message}";
        }
    }

    private async void MapBrowser_NavigationCompleted(
        object? sender,
        CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_pointsSent)
            return;

        if (!e.IsSuccess)
        {
            MapStatusTextBlock.Text = "Не удалось загрузить карту. Проверьте подключение к интернету.";
            return;
        }

        try
        {
            var json = JsonSerializer.Serialize(_points, JsonOptions);
            await MapBrowser.ExecuteScriptAsync($"window.setProperties({json});");
            _pointsSent = true;
            MapStatusTextBlock.Text = $"Карта загружена. Объектов с координатами: {_points.Count}.";
        }
        catch (Exception exception)
        {
            MapStatusTextBlock.Text = $"Карта открыта, но не удалось отобразить точки: {exception.Message}";
        }
    }

    private void CoreWebView2_NewWindowRequested(
        object? sender,
        CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return;

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
            MapStatusTextBlock.Text = "Не удалось открыть ссылку во внешнем браузере.";
        }
    }
}