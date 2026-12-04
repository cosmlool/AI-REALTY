using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using AIRealty.Application.Contracts;
using AIRealty.Application.Services;

namespace AIRealty.Desktop;

public partial class MainWindow : Window
{
    private readonly IUnifiedPropertySearchService _searchService;

    public MainWindow(IUnifiedPropertySearchService searchService)
    {
        _searchService = searchService;
        InitializeComponent();
    }

    private async void SearchButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SearchStatusTextBlock.Text = "Поиск…";
            ResultsDataGrid.IsEnabled = false;

            var minPrice = ParseScaled(MinPriceTextBox.Text, 100, "Минимальная цена");
            var maxPrice = ParseScaled(MaxPriceTextBox.Text, 100, "Максимальная цена");
            var minArea = ParseScaled(MinAreaTextBox.Text, 100, "Минимальная площадь");
            var maxArea = ParseScaled(MaxAreaTextBox.Text, 100, "Максимальная площадь");
            var sourceId = ParseSourceId(SourceIdTextBox.Text);

            if (minPrice.HasValue && maxPrice.HasValue && minPrice > maxPrice)
                throw new FormatException("Минимальная цена не может быть больше максимальной.");
            if (minArea.HasValue && maxArea.HasValue && minArea > maxArea)
                throw new FormatException("Минимальная площадь не может быть больше максимальной.");

            var filter = new UnifiedPropertySearchFilter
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
                PageSize = 100
            };

            var result = await _searchService.SearchAsync(filter);
            ResultsDataGrid.ItemsSource = result.Items.Select(x => new UnifiedSearchGridRow(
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
                x.HasVerifiedContact ? "Подтверждён" : x.HasContact ? "Есть" : "Нет",
                x.Status,
                x.SourceUrl)).ToList();

            ResultsCountTextBlock.Text = $"Найдено: {result.TotalCount}. Показано: {result.Items.Count} (максимум 100 за запрос).";
            SearchStatusTextBlock.Text = "Готово";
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
        finally
        {
            ResultsDataGrid.IsEnabled = true;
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
