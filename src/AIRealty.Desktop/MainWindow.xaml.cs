using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using AIRealty.Application.Contracts;
using AIRealty.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace AIRealty.Desktop;

public partial class MainWindow : Window
{
    private const int SearchPageSize = 100;
    private readonly IUnifiedPropertySearchService _searchService;
    private readonly IPropertyRecordDetailsService _detailsService;
    private readonly IServiceScopeFactory _scopeFactory;
    private UnifiedPropertySearchFilter? _currentFilter;
    private int _currentPage = 1;
    private int _totalPages = 1;

    public MainWindow(
        IUnifiedPropertySearchService searchService,
        IPropertyRecordDetailsService detailsService,
        IServiceScopeFactory scopeFactory)
    {
        _searchService = searchService;
        _detailsService = detailsService;
        _scopeFactory = scopeFactory;
        InitializeComponent();
    }

    public void OpenDealRequestOffer(long dealRequestId, long offerId)
    {
        Activate();
        using var scope = _scopeFactory.CreateScope();
        var window = scope.ServiceProvider.GetRequiredService<DealRequestsWindow>();
        window.InitialDealRequestId = dealRequestId;
        window.InitialOfferId = offerId;
        window.Owner = this;
        window.ShowDialog();
    }


    private void ShowUnifiedSearchButton_Click(object sender, RoutedEventArgs e)
    {
        Activate();
        SearchTextBox.Focus();
    }

    private void OpenListingsButton_Click(object sender, RoutedEventArgs e) =>
        OpenWorkspaceSection("Listings");

    private void OpenDirectSearchButton_Click(object sender, RoutedEventArgs e) =>
        OpenWorkspaceSection("DirectSearch");

    private void OpenOwnersButton_Click(object sender, RoutedEventArgs e) =>
        OpenWorkspaceSection("Owners");

    private void OpenMapButton_Click(object sender, RoutedEventArgs e) =>
        OpenWorkspaceSection("Map");

    private void OpenClientsButton_Click(object sender, RoutedEventArgs e) =>
        OpenWorkspaceSection("Clients");

    private void OpenSourcesButton_Click(object sender, RoutedEventArgs e) =>
        OpenWorkspaceSection("Sources");

    private void OpenWorkspaceSection(string sectionKey)
    {
        using var scope = _scopeFactory.CreateScope();
        var window = scope.ServiceProvider.GetRequiredService<WorkspaceSectionWindow>();
        window.SectionKey = sectionKey;
        window.Owner = this;
        window.ShowDialog();
    }

    private void OpenDealRequestsButton_Click(object sender, RoutedEventArgs e)
    {
        using var scope = _scopeFactory.CreateScope();
        var window = scope.ServiceProvider.GetRequiredService<DealRequestsWindow>();
        window.Owner = this;
        window.ShowDialog();
    }

    private void OpenCalendarButton_Click(object sender, RoutedEventArgs e)
    {
        using var scope = _scopeFactory.CreateScope();
        var window = scope.ServiceProvider.GetRequiredService<CalendarWindow>();
        window.Owner = this;
        window.ShowDialog();
    }

    private void OpenNotificationSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        using var scope = _scopeFactory.CreateScope();
        var window = scope.ServiceProvider.GetRequiredService<NotificationSettingsWindow>();
        window.Owner = this;
        window.ShowDialog();
    }

    private async void SearchButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _currentFilter = BuildFilter();
            _currentPage = 1;
            await LoadPageAsync(_currentPage);
        }
        catch (FormatException exception)
        {
            SearchStatusTextBlock.Text = "Проверьте фильтры";
            MessageBox.Show(exception.Message, "Некорректный фильтр", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception exception)
        {
            SearchStatusTextBlock.Text = "Ошибка поиска";
            MessageBox.Show($"Не удалось выполнить поиск: {exception.Message}", "AI-REALTY", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private UnifiedPropertySearchFilter BuildFilter()
    {
        var minPrice = ParseScaled(MinPriceTextBox.Text, 100, "Минимальная цена");
        var maxPrice = ParseScaled(MaxPriceTextBox.Text, 100, "Максимальная цена");
        var minArea = ParseScaled(MinAreaTextBox.Text, 100, "Минимальная площадь");
        var maxArea = ParseScaled(MaxAreaTextBox.Text, 100, "Максимальная площадь");
        var sourceId = ParseSourceId(SourceIdTextBox.Text);

        if (minPrice.HasValue && maxPrice.HasValue && minPrice > maxPrice)
            throw new FormatException("Минимальная цена не может быть больше максимальной.");
        if (minArea.HasValue && maxArea.HasValue && minArea > maxArea)
            throw new FormatException("Минимальная площадь не может быть больше максимальной.");

        return new UnifiedPropertySearchFilter
        {
            SearchText = EmptyToNull(SearchTextBox.Text),
            Region = EmptyToNull(RegionTextBox.Text),
            City = EmptyToNull(CityTextBox.Text),
            District = EmptyToNull(DistrictTextBox.Text),
            AddressText = EmptyToNull(AddressTextBox.Text),
            PropertyType = GetComboValue(PropertyTypeComboBox),
            DealType = GetComboValue(DealTypeComboBox),
            MinPriceMinor = minPrice,
            MaxPriceMinor = maxPrice,
            MinAreaHundredthsSqm = minArea,
            MaxAreaHundredthsSqm = maxArea,
            SourceId = sourceId,
            HasContact = HasContactCheckBox.IsChecked,
            HasVerifiedContact = HasVerifiedContactCheckBox.IsChecked,
            Page = 1,
            PageSize = SearchPageSize
        };
    }

    private async Task LoadPageAsync(int page)
    {
        if (_currentFilter is null)
            return;

        SearchStatusTextBlock.Text = "Поиск…";
        ResultsDataGrid.IsEnabled = false;
        PreviousPageButton.IsEnabled = false;
        NextPageButton.IsEnabled = false;

        try
        {
            var filter = _currentFilter with { Page = page, PageSize = SearchPageSize };
            var result = await _searchService.SearchAsync(filter);
            _currentPage = result.Page;
            _totalPages = Math.Max(1, (int)Math.Ceiling(result.TotalCount / (double)result.PageSize));

            ResultsDataGrid.ItemsSource = result.Items.Select(x => new UnifiedSearchGridRow(
                x.ResultKind,
                x.RecordId,
                x.ResultKind == "Listing" ? "Объявление" : "Объект · не подтверждён",
                x.Title ?? "Без названия",
                x.SourceName,
                x.City ?? "—",
                x.District ?? "—",
                x.AddressText ?? "—",
                x.PropertyType ?? "—",
                x.DealType ?? "—",
                x.PriceMinor.HasValue
                    ? $"{(x.PriceMinor.Value / 100m).ToString("N0", CultureInfo.GetCultureInfo("ru-RU"))} {x.CurrencyCode ?? "RUB"}"
                    : "—",
                x.AreaHundredthsSqm.HasValue
                    ? $"{(x.AreaHundredthsSqm.Value / 100m).ToString("N2", CultureInfo.GetCultureInfo("ru-RU"))} м²"
                    : "—",
                x.Floor is not null ? (x.FloorsTotal.HasValue ? $"{x.Floor}/{x.FloorsTotal.Value}" : x.Floor) : "—",
                x.HasVerifiedContact ? "Подтверждён" : x.HasContact ? "Есть · не подтверждён" : "Нет",
                x.Status,
                x.SourceUrl)).ToList();

            ResultsCountTextBlock.Text = $"Найдено: {result.TotalCount}. На странице: {result.Items.Count}.";
            PageInfoTextBlock.Text = $"Страница {_currentPage} из {_totalPages}";
            PreviousPageButton.IsEnabled = _currentPage > 1;
            NextPageButton.IsEnabled = _currentPage < _totalPages;
            SearchStatusTextBlock.Text = "Готово";
        }
        finally
        {
            ResultsDataGrid.IsEnabled = true;
        }
    }

    private async void PreviousPageButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPage > 1)
            await LoadPageAsync(_currentPage - 1);
    }

    private async void NextPageButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPage < _totalPages)
            await LoadPageAsync(_currentPage + 1);
    }

    private async void OpenDetailsButton_Click(object sender, RoutedEventArgs e)
    {
        if (ResultsDataGrid.SelectedItem is not UnifiedSearchGridRow selected)
        {
            MessageBox.Show("Сначала выберите запись в таблице.", "Карточка записи",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            SearchStatusTextBlock.Text = "Загружаем карточку…";
            var details = await _detailsService.GetAsync(selected.ResultKind, selected.RecordId);
            if (details is null)
            {
                MessageBox.Show("Запись больше не найдена в локальной базе.", "Карточка записи",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            new RecordDetailsWindow(details) { Owner = this }.ShowDialog();
            SearchStatusTextBlock.Text = "Готово";
        }
        catch (Exception exception)
        {
            SearchStatusTextBlock.Text = "Ошибка карточки";
            MessageBox.Show($"Не удалось открыть карточку: {exception.Message}", "AI-REALTY",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? GetComboValue(ComboBox comboBox)
    {
        if (comboBox.SelectedItem is ComboBoxItem item)
            return EmptyToNull(item.Tag?.ToString() ?? item.Content?.ToString());

        return EmptyToNull(comboBox.Text);
    }

    private static long? ParseSourceId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) && result > 0)
            return result;

        throw new FormatException("ID источника должен быть положительным целым числом.");
    }

    private static long? ParseScaled(string? value, decimal scale, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var styles = NumberStyles.Number;
        var parsed = decimal.TryParse(value, styles, CultureInfo.GetCultureInfo("ru-RU"), out var result) ||
                     decimal.TryParse(value, styles, CultureInfo.InvariantCulture, out result);
        if (!parsed || result < 0)
            throw new FormatException($"{fieldName}: введите неотрицательное число.");

        var scaled = decimal.Round(result * scale, 0, MidpointRounding.AwayFromZero);
        if (scaled > long.MaxValue)
            throw new FormatException($"{fieldName}: значение слишком большое.");

        return (long)scaled;
    }

    private void SourceLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        if (Uri.TryCreate(e.Uri?.ToString(), UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }

        e.Handled = true;
    }

    private sealed record UnifiedSearchGridRow(
        string ResultKind,
        long RecordId,
        string KindDisplay,
        string Title,
        string SourceName,
        string City,
        string District,
        string AddressText,
        string PropertyType,
        string DealType,
        string PriceDisplay,
        string AreaDisplay,
        string FloorDisplay,
        string ContactDisplay,
        string Status,
        string? SourceUrl);
}
