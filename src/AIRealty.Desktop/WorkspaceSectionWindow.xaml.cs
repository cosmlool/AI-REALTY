using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Windows;
using AIRealty.Application.Abstractions;
using AIRealty.Application.Contracts;
using AIRealty.Application.Services;
using AIRealty.Domain.Entities;
using AIRealty.Integrations.Sources;
using Microsoft.EntityFrameworkCore;

namespace AIRealty.Desktop;

public partial class WorkspaceSectionWindow : Window
{
    private readonly IAppDbContext _db;
    private readonly IUnifiedPropertySearchService _searchService;
    private readonly IDealRequestWorkspaceService _workspaceService;
    private readonly IPropertyRecordDetailsService _detailsService;
    private readonly IPropertyDiscoveryService _propertyDiscoveryService;
    private readonly OpenStreetMapPropertyDiscoveryAdapter _openStreetMapAdapter;
    private CancellationTokenSource? _openStreetMapImportCancellation;

    private IReadOnlyList<MapPoint> _mapPoints = Array.Empty<MapPoint>();

    public string SectionKey { get; set; } = string.Empty;

    public WorkspaceSectionWindow(
        IAppDbContext db,
        IUnifiedPropertySearchService searchService,
        IDealRequestWorkspaceService workspaceService,
        IPropertyRecordDetailsService detailsService,
        IPropertyDiscoveryService propertyDiscoveryService,
        OpenStreetMapPropertyDiscoveryAdapter openStreetMapAdapter)
    {
        _db = db;
        _searchService = searchService;
        _workspaceService = workspaceService;
        _detailsService = detailsService;
        _propertyDiscoveryService = propertyDiscoveryService;
        _openStreetMapAdapter = openStreetMapAdapter;
        InitializeComponent();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e) =>
        await LoadSectionAsync();

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) =>
        await LoadSectionAsync();

    private async Task LoadSectionAsync()
    {
        RecordsDataGrid.IsEnabled = false;
        RefreshButton.IsEnabled = false;
        AddClientButton.Visibility = Visibility.Collapsed;
        OpenDetailsButton.Visibility = Visibility.Collapsed;
        OpenInteractiveMapButton.Visibility = Visibility.Collapsed;
        ImportOpenStreetMapButton.Visibility = Visibility.Collapsed;
        OpenOpenStreetMapDiagnosticsButton.Visibility = Visibility.Collapsed;
        CancelOpenStreetMapImportButton.Visibility = Visibility.Collapsed;
        OpenStreetMapImportProgressBar.Visibility = Visibility.Collapsed;

        try
        {
            switch (SectionKey)
            {
                case "Listings":
                    await LoadListingsAsync();
                    break;
                case "DirectSearch":
                    await LoadDirectSearchAsync();
                    break;
                case "Owners":
                    await LoadOwnersAsync();
                    break;
                case "Map":
                    await LoadMapAsync();
                    break;
                case "Clients":
                    await LoadClientsAsync();
                    break;
                case "Sources":
                    await LoadSourcesAsync();
                    break;
                default:
                    SectionTitleTextBlock.Text = "Раздел не найден";
                    SectionDescriptionTextBlock.Text = "Вернитесь к единому поиску и выберите раздел из меню.";
                    RecordsDataGrid.ItemsSource = null;
                    SectionStatusTextBlock.Text = string.Empty;
                    break;
            }
        }
        catch (Exception exception)
        {
            SectionStatusTextBlock.Text = "Не удалось загрузить данные.";
            MessageBox.Show($"Ошибка раздела: {exception.Message}", "AI-REALTY",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            RecordsDataGrid.IsEnabled = true;
            RefreshButton.IsEnabled = true;
        }
    }

    private async Task LoadListingsAsync()
    {
        SectionTitleTextBlock.Text = "Объявления и объекты";
        SectionDescriptionTextBlock.Text =
            "Объявления из подключённых источников. В каждой записи сохранены источник и исходная ссылка.";
        var result = await _searchService.SearchAsync(new UnifiedPropertySearchFilter
        {
            Page = 1,
            PageSize = 100
        });
        RecordsDataGrid.ItemsSource = result.Items.Select(x => new WorkspaceGridRow(
            x.RecordId,
            x.ResultKind == "Listing" ? "Объявление" : "Объект прямого поиска",
            x.Title ?? "Без названия",
            Address: x.AddressText,
            City: x.City,
            PropertyType: x.PropertyType,
            DealType: x.DealType,
            Price: FormatMoney(x.PriceMinor, x.CurrencyCode),
            Area: FormatArea(x.AreaHundredthsSqm),
            Source: x.SourceName,
            Status: x.Status,
            ContactStatus: x.HasVerifiedContact ? "Контакт подтверждён" : x.HasContact ? "Контакт не проверен" : "Нет контакта",
            SourceUrl: x.SourceUrl,
            ResultKind: x.ResultKind)).ToList();
        OpenDetailsButton.Visibility = Visibility.Visible;
        SectionStatusTextBlock.Text = $"Показано {result.Items.Count} из {result.TotalCount}. Для просмотра карточки выберите строку.";
    }

    private async Task LoadDirectSearchAsync()
    {
        SectionTitleTextBlock.Text = "Прямой поиск объектов";
        SectionDescriptionTextBlock.Text =
            "Объекты, найденные вне обычных объявлений. OpenStreetMap contributors, лицензия ODbL 1.0 (openstreetmap.org/copyright). Эти записи — географические зацепки, а не подтверждение собственника, аренды, продажи или доступности.";
        var rows = await (
            from lead in _db.PropertyLeads.AsNoTracking()
            join source in _db.Sources.AsNoTracking() on lead.SourceId equals source.Id
            orderby lead.LastSeenUtc descending
            select new WorkspaceGridRow(
                lead.Id, "Потенциальный объект", lead.DisplayName ?? "Без названия",
                null, null, null, null, null,
                lead.AddressText, lead.City, lead.PropertyType, null, null,
                FormatArea(lead.ApproxAreaHundredthsSqm), source.DisplayName,
                lead.DiscoveryStatus, null, lead.ConfidenceScore,
                null, null, null, lead.SourceUrl, "PropertyLead")
        ).Take(500).ToListAsync();
        RecordsDataGrid.ItemsSource = rows;
        OpenDetailsButton.Visibility = Visibility.Visible;
        ImportOpenStreetMapButton.Visibility = Visibility.Visible;
        OpenOpenStreetMapDiagnosticsButton.Visibility = Visibility.Visible;
        SectionStatusTextBlock.Text = $"Загружено записей: {rows.Count}. Неподтверждённая запись не считается доказанным правом собственности.";
    }

    private void OpenOpenStreetMapDiagnosticsButton_Click(object sender, RoutedEventArgs e)
    {
        var diagnosticsDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AI-REALTY", "OpenStreetMap", "scan-work");
        var reportPath = Path.Combine(diagnosticsDirectory, "boundary-diagnostics-latest.json");

        try
        {
            Directory.CreateDirectory(diagnosticsDirectory);
            var targetPath = File.Exists(reportPath) ? reportPath : diagnosticsDirectory;
            Process.Start(new ProcessStartInfo
            {
                FileName = targetPath,
                UseShellExecute = true
            });

            SectionStatusTextBlock.Text = File.Exists(reportPath)
                ? "Открыт последний отчёт OSM. При необходимости приложите boundary-diagnostics-latest.json к сообщению."
                : "Отчёта пока нет. Сначала запустите «Импортировать OpenStreetMap», затем откройте отчёт повторно.";
        }
        catch (Exception exception)
        {
            MessageBox.Show($"Не удалось открыть диагностику OpenStreetMap: {exception.Message}", "AI-REALTY",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void ImportOpenStreetMapButton_Click(object sender, RoutedEventArgs e)
    {
        if (_openStreetMapImportCancellation is not null)
            return;

        var cancellation = new CancellationTokenSource();
        _openStreetMapImportCancellation = cancellation;
        _openStreetMapAdapter.ProgressChanged += OpenStreetMapAdapter_ProgressChanged;
        ImportOpenStreetMapButton.IsEnabled = false;
        RefreshButton.IsEnabled = false;
        CancelOpenStreetMapImportButton.Visibility = Visibility.Visible;
        CancelOpenStreetMapImportButton.IsEnabled = true;
        OpenStreetMapImportProgressBar.Visibility = Visibility.Visible;
        OpenStreetMapImportProgressBar.IsIndeterminate = true;
        OpenStreetMapImportProgressBar.Value = 0;

        var totalReceived = 0;
        var totalCreated = 0;
        var totalUpdated = 0;
        var totalUnchanged = 0;
        var pageCount = 0;
        var cancelled = false;
        var failed = false;
        string? failureMessage = null;

        try
        {
            const string sourceCode = "openstreetmap-central-fed-district";
            var source = await _db.Sources.SingleOrDefaultAsync(x => x.Code == sourceCode, cancellation.Token);
            if (source is null)
            {
                var now = DateTimeOffset.UtcNow;
                source = new Source
                {
                    Code = sourceCode,
                    DisplayName = "OpenStreetMap — коммерческие объекты Москвы и Московской области",
                    AdapterKind = "PropertyDiscovery",
                    SourceCategory = "OpenMapData",
                    IsEnabled = true,
                    PollIntervalSeconds = 86_400,
                    CreatedUtc = now,
                    UpdatedUtc = now
                };
                _db.Sources.Add(source);
                await _db.SaveChangesAsync(cancellation.Token);
            }

            var hasMore = true;
            while (hasMore && pageCount < 1000)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                SectionStatusTextBlock.Text = pageCount == 0
                    ? "Подготовка PBF и регионального SQLite-снимка..."
                    : $"Сохранение в общей базе: страниц {pageCount}, записей получено {totalReceived:N0}.";
                var result = await _propertyDiscoveryService.DiscoverAsync(source.Id, null, cancellation.Token);
                if (result.Status is not ("Completed" or "CompletedWithWarnings"))
                {
                    failed = true;
                    hasMore = false;
                    failureMessage = await _db.CollectionRuns.AsNoTracking()
                        .Where(x => x.Id == result.CollectionRunId)
                        .Select(x => x.ErrorSummary)
                        .FirstOrDefaultAsync(CancellationToken.None);
                    break;
                }

                totalReceived += result.ItemsReceived;
                totalCreated += result.ItemsCreated;
                totalUpdated += result.ItemsUpdated;
                totalUnchanged += result.ItemsUnchanged;
                hasMore = result.HasMore;
                pageCount++;
                SectionStatusTextBlock.Text =
                    $"Сохранение в AI-REALTY: страниц {pageCount}; получено {totalReceived:N0}; создано {totalCreated:N0}; обновлено {totalUpdated:N0}.";
            }

            await LoadDirectSearchAsync();
            if (failed)
                SectionStatusTextBlock.Text = $"Импорт завершился ошибкой. {failureMessage ?? "Подробности записаны в журнал запуска источника."} Ранее успешно сохранённые страницы сохранены.";
            else if (hasMore)
                SectionStatusTextBlock.Text = $"Импорт остановлен после {pageCount} страниц. Получено: {totalReceived:N0}; создано: {totalCreated:N0}; обновлено: {totalUpdated:N0}; без изменений: {totalUnchanged:N0}. Повторный запуск продолжит с курсора.";
            else
                SectionStatusTextBlock.Text = $"Импорт OpenStreetMap завершён. Получено: {totalReceived:N0}; создано: {totalCreated:N0}; обновлено: {totalUpdated:N0}; без изменений: {totalUnchanged:N0}. Географические зацепки ODbL не подтверждают собственность или доступность.";
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
            await LoadDirectSearchAsync();
            SectionStatusTextBlock.Text =
                $"Импорт отменён. Уже сохранённые страницы оставлены в базе; текущая незавершённая страница откатана. Получено: {totalReceived:N0}; создано: {totalCreated:N0}; обновлено: {totalUpdated:N0}. Повторный запуск продолжит с последнего сохранённого курсора.";
        }
        catch (Exception exception)
        {
            SectionStatusTextBlock.Text = "Не удалось выполнить импорт OpenStreetMap.";
            MessageBox.Show($"Ошибка импорта OpenStreetMap: {exception.Message}", "AI-REALTY",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _openStreetMapAdapter.ProgressChanged -= OpenStreetMapAdapter_ProgressChanged;
            _openStreetMapImportCancellation = null;
            cancellation.Dispose();
            ImportOpenStreetMapButton.IsEnabled = true;
            RefreshButton.IsEnabled = true;
            CancelOpenStreetMapImportButton.Visibility = Visibility.Collapsed;
            OpenStreetMapImportProgressBar.Visibility = Visibility.Collapsed;
            if (cancelled)
                OpenStreetMapImportProgressBar.Value = 0;
        }
    }

    private void CancelOpenStreetMapImportButton_Click(object sender, RoutedEventArgs e)
    {
        CancelOpenStreetMapImportButton.IsEnabled = false;
        SectionStatusTextBlock.Text = "Отправляю запрос на отмену. Текущая операция завершится безопасно...";
        _openStreetMapImportCancellation?.Cancel();
    }

    private void OpenStreetMapAdapter_ProgressChanged(OpenStreetMapImportProgress progress)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_openStreetMapImportCancellation is null)
                return;

            SectionStatusTextBlock.Text = progress.Message;
            if (progress.Phase == "Downloading" && progress.Total is > 0 && progress.Completed.HasValue)
            {
                OpenStreetMapImportProgressBar.IsIndeterminate = false;
                OpenStreetMapImportProgressBar.Value =
                    Math.Clamp(progress.Completed.Value * 100d / progress.Total.Value, 0, 100);
            }
            else
            {
                OpenStreetMapImportProgressBar.IsIndeterminate = true;
            }
        }));
    }

    private async Task LoadOwnersAsync()
    {
        SectionTitleTextBlock.Text = "Собственники и контакты";
        SectionDescriptionTextBlock.Text =
            "Контакты и заявленные роли из найденных источников. Статус «Не проверен» не подтверждает, что контакт является собственником.";
        var rows = await (
            from contact in _db.Contacts.AsNoTracking()
            where !contact.IsArchived
            join owner in _db.OwnerLeads.AsNoTracking() on contact.Id equals owner.ContactId into ownerGroup
            from owner in ownerGroup.DefaultIfEmpty()
            orderby contact.DisplayName
            select new WorkspaceGridRow(
                contact.Id,
                owner == null ? "Контакт" : "Связь с объектом",
                contact.DisplayName,
                contact.CompanyName, contact.Phone, contact.Email,
                owner == null ? "Не указана" : owner.ClaimedRole,
                owner == null ? "Не проверен" : owner.VerificationStatus,
                null, null, null, null, null, null, null,
                owner == null ? "Контакт" : owner.LeadStatus,
                null, owner == null ? null : owner.ConfidenceScore,
                null, null, null, null, null)
        ).Take(1000).ToListAsync();
        RecordsDataGrid.ItemsSource = rows;
        SectionStatusTextBlock.Text = $"Показано контактов и связей: {rows.Count}. Источник и доказательства доступны в карточке соответствующей записи.";
    }

    private async Task LoadMapAsync()
    {
        SectionTitleTextBlock.Text = "Карта объектов";
        SectionDescriptionTextBlock.Text =
            "Интерактивная карта OpenStreetMap показывает только объявления и потенциальные объекты с сохранёнными координатами. Точки не вычисляются и не подменяются приблизительными адресами.";
        var listings = await (
            from listing in _db.Listings.AsNoTracking()
            join source in _db.Sources.AsNoTracking() on listing.SourceId equals source.Id
            where !listing.IsArchived && listing.LatitudeE6.HasValue && listing.LongitudeE6.HasValue
            select new WorkspaceGridRow(
                listing.Id, "Объявление", listing.Title ?? "Без названия",
                null, null, null, null, null,
                listing.AddressText, listing.City, null, null, null, null,
                source.DisplayName, listing.ListingStatus, null, null,
                FormatCoordinate(listing.LatitudeE6), FormatCoordinate(listing.LongitudeE6),
                null, listing.SourceUrl, "Listing")
        ).ToListAsync();

        var leads = await (
            from lead in _db.PropertyLeads.AsNoTracking()
            join source in _db.Sources.AsNoTracking() on lead.SourceId equals source.Id
            where lead.LatitudeE6.HasValue && lead.LongitudeE6.HasValue
            select new WorkspaceGridRow(
                lead.Id, "Потенциальный объект", lead.DisplayName ?? "Без названия",
                null, null, null, null, null,
                lead.AddressText, lead.City, null, null, null, null,
                source.DisplayName, lead.DiscoveryStatus, null, null,
                FormatCoordinate(lead.LatitudeE6), FormatCoordinate(lead.LongitudeE6),
                null, lead.SourceUrl, "PropertyLead")
        ).ToListAsync();

        var rows = listings.Concat(leads).ToList();
        _mapPoints = rows.Select(row =>
        {
            if (!double.TryParse(row.Latitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var latitude) ||
                !double.TryParse(row.Longitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var longitude))
                return null;

            return new MapPoint(row.RecordId, row.ResultKind ?? string.Empty, row.Title,
                row.City, row.Address, row.Source, row.SourceUrl, latitude, longitude);
        }).Where(point => point is not null).Cast<MapPoint>().ToList();

        RecordsDataGrid.ItemsSource = rows;
        OpenDetailsButton.Visibility = Visibility.Visible;
        OpenInteractiveMapButton.Visibility = Visibility.Visible;
        SectionStatusTextBlock.Text = $"Объектов с координатами: {_mapPoints.Count}. Нажмите «Открыть интерактивную карту» для просмотра точек.";
    }

    private async Task LoadClientsAsync()
    {
        SectionTitleTextBlock.Text = "Клиенты";
        SectionDescriptionTextBlock.Text =
            "Контактная база, используемая при создании заявок. Нового клиента можно добавить здесь или в разделе «Заявки».";
        var clients = await _workspaceService.GetClientsAsync();
        RecordsDataGrid.ItemsSource = clients.Select(x => new WorkspaceGridRow(
            x.Id, "Клиент / контакт", x.DisplayName,
            Company: x.CompanyName, Role: x.ContactType)).ToList();
        AddClientButton.Visibility = Visibility.Visible;
        SectionStatusTextBlock.Text = $"Клиентов и контактов: {clients.Count}.";
    }

    private async Task LoadSourcesAsync()
    {
        SectionTitleTextBlock.Text = "Источники данных";
        SectionDescriptionTextBlock.Text =
            "Список зарегистрированных источников. Наличие источника в списке ещё не означает, что для него подключён рабочий адаптер.";
        var rows = await _db.Sources.AsNoTracking()
            .OrderBy(x => x.DisplayName)
            .Select(x => new WorkspaceGridRow(
                x.Id, x.AdapterKind, x.DisplayName,
                null, null, null, null, x.SourceCategory,
                null, null, null, null, null, null, x.Code,
                x.IsEnabled ? "Включён" : "Отключён",
                null, null, null, null,
                x.PollIntervalSeconds.ToString(CultureInfo.InvariantCulture) + " сек.",
                null, null))
            .ToListAsync();
        RecordsDataGrid.ItemsSource = rows;
        SectionStatusTextBlock.Text = $"Зарегистрировано источников: {rows.Count}.";
    }

    private void OpenInteractiveMapButton_Click(object sender, RoutedEventArgs e)
    {
        new MapWindow(_mapPoints) { Owner = this }.ShowDialog();
    }

    private async void AddClientButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new QuickContactWindow { Owner = this };
        if (dialog.ShowDialog() != true || dialog.CreatedContact is null)
            return;

        try
        {
            await _workspaceService.CreateClientAsync(dialog.CreatedContact);
            await LoadClientsAsync();
        }
        catch (Exception exception)
        {
            MessageBox.Show($"Не удалось сохранить клиента: {exception.Message}", "AI-REALTY",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void OpenDetailsButton_Click(object sender, RoutedEventArgs e)
    {
        if (RecordsDataGrid.SelectedItem is not WorkspaceGridRow selected ||
            string.IsNullOrWhiteSpace(selected.ResultKind))
        {
            MessageBox.Show("Выберите запись, для которой доступна карточка объекта.", "Карточка записи",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var details = await _detailsService.GetAsync(selected.ResultKind, selected.RecordId);
            if (details is null)
            {
                MessageBox.Show("Запись больше не найдена в локальной базе.", "Карточка записи",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            new RecordDetailsWindow(details) { Owner = this }.ShowDialog();
        }
        catch (Exception exception)
        {
            MessageBox.Show($"Не удалось открыть карточку: {exception.Message}", "AI-REALTY",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string? FormatMoney(long? minor, string? currency) =>
        minor.HasValue
            ? $"{(minor.Value / 100m).ToString("N0", CultureInfo.GetCultureInfo("ru-RU"))} {currency ?? "RUB"}"
            : null;

    private static string? FormatArea(long? hundredths) =>
        hundredths.HasValue
            ? $"{(hundredths.Value / 100m).ToString("N2", CultureInfo.GetCultureInfo("ru-RU"))} м²"
            : null;

    private static string? FormatCoordinate(int? value) =>
        value.HasValue ? (value.Value / 1_000_000m).ToString("F6", CultureInfo.InvariantCulture) : null;

    private sealed record WorkspaceGridRow(
        long RecordId,
        string RecordType,
        string Title,
        string? Company = null,
        string? Phone = null,
        string? Email = null,
        string? Role = null,
        string? Verification = null,
        string? Address = null,
        string? City = null,
        string? PropertyType = null,
        string? DealType = null,
        string? Price = null,
        string? Area = null,
        string? Source = null,
        string? Status = null,
        string? ContactStatus = null,
        int? Confidence = null,
        string? Latitude = null,
        string? Longitude = null,
        string? NextRun = null,
        string? SourceUrl = null,
        string? ResultKind = null);
}