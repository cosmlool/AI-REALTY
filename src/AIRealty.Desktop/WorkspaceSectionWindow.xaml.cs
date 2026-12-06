using System.Diagnostics;
using System.Globalization;
using System.Windows;
using AIRealty.Application.Abstractions;
using AIRealty.Application.Contracts;
using AIRealty.Application.Services;
using Microsoft.EntityFrameworkCore;

namespace AIRealty.Desktop;

public partial class WorkspaceSectionWindow : Window
{
    private readonly IAppDbContext _db;
    private readonly IUnifiedPropertySearchService _searchService;
    private readonly IDealRequestWorkspaceService _workspaceService;
    private readonly IPropertyRecordDetailsService _detailsService;

    public string SectionKey { get; set; } = string.Empty;

    public WorkspaceSectionWindow(
        IAppDbContext db,
        IUnifiedPropertySearchService searchService,
        IDealRequestWorkspaceService workspaceService,
        IPropertyRecordDetailsService detailsService)
    {
        _db = db;
        _searchService = searchService;
        _workspaceService = workspaceService;
        _detailsService = detailsService;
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
            "Объекты, найденные вне обычных объявлений. Записи остаются потенциальными объектами до отдельного подтверждения.";
        var rows = await (
            from lead in _db.PropertyLeads.AsNoTracking()
            join source in _db.Sources.AsNoTracking() on lead.SourceId equals source.Id
            orderby lead.LastSeenUtc descending
            select new WorkspaceGridRow(
                lead.Id, "Потенциальный объект", lead.DisplayName ?? "Без названия",
                Address: lead.AddressText, City: lead.City, PropertyType: lead.PropertyType,
                Area: FormatArea(lead.ApproxAreaHundredthsSqm), Source: source.DisplayName,
                Status: lead.DiscoveryStatus, Confidence: lead.ConfidenceScore,
                SourceUrl: lead.SourceUrl, ResultKind: "PropertyLead")
        ).Take(500).ToListAsync();
        RecordsDataGrid.ItemsSource = rows;
        OpenDetailsButton.Visibility = Visibility.Visible;
        SectionStatusTextBlock.Text = $"Загружено записей: {rows.Count}. Неподтверждённая запись не считается доказанным правом собственности.";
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
                Company: contact.CompanyName,
                Phone: contact.Phone,
                Email: contact.Email,
                Role: owner == null ? "Не указана" : owner.ClaimedRole,
                Verification: owner == null ? "Не проверен" : owner.VerificationStatus,
                Status: owner == null ? "Контакт" : owner.LeadStatus,
                Confidence: owner == null ? null : owner.ConfidenceScore)
        ).Take(1000).ToListAsync();
        RecordsDataGrid.ItemsSource = rows;
        SectionStatusTextBlock.Text = $"Показано контактов и связей: {rows.Count}. Источник и доказательства доступны в карточке соответствующей записи.";
    }

    private async Task LoadMapAsync()
    {
        SectionTitleTextBlock.Text = "Карта объектов";
        SectionDescriptionTextBlock.Text =
            "Пока картографический провайдер не выбран, здесь доступен список объектов с координатами. Интерактивную карту подключим отдельным этапом без выдуманных точек.";
        var listings = await (
            from listing in _db.Listings.AsNoTracking()
            join source in _db.Sources.AsNoTracking() on listing.SourceId equals source.Id
            where !listing.IsArchived && listing.LatitudeE6.HasValue && listing.LongitudeE6.HasValue
            select new WorkspaceGridRow(
                listing.Id, "Объявление", listing.Title ?? "Без названия",
                Address: listing.AddressText, City: listing.City, Source: source.DisplayName,
                Status: listing.ListingStatus,
                Latitude: FormatCoordinate(listing.LatitudeE6),
                Longitude: FormatCoordinate(listing.LongitudeE6),
                SourceUrl: listing.SourceUrl, ResultKind: "Listing")
        ).ToListAsync();

        var leads = await (
            from lead in _db.PropertyLeads.AsNoTracking()
            join source in _db.Sources.AsNoTracking() on lead.SourceId equals source.Id
            where lead.LatitudeE6.HasValue && lead.LongitudeE6.HasValue
            select new WorkspaceGridRow(
                lead.Id, "Потенциальный объект", lead.DisplayName ?? "Без названия",
                Address: lead.AddressText, City: lead.City, Source: source.DisplayName,
                Status: lead.DiscoveryStatus,
                Latitude: FormatCoordinate(lead.LatitudeE6),
                Longitude: FormatCoordinate(lead.LongitudeE6),
                SourceUrl: lead.SourceUrl, ResultKind: "PropertyLead")
        ).ToListAsync();

        var rows = listings.Concat(leads).ToList();
        RecordsDataGrid.ItemsSource = rows;
        OpenDetailsButton.Visibility = Visibility.Visible;
        SectionStatusTextBlock.Text = $"Объектов с координатами: {rows.Count}. Это пока табличный режим; интерактивный картографический слой ещё не подключён.";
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
                Source: x.Code,
                Status: x.IsEnabled ? "Включён" : "Отключён",
                Verification: x.SourceCategory,
                NextRun: x.PollIntervalSeconds.ToString(CultureInfo.InvariantCulture) + " сек."))
            .ToListAsync();
        RecordsDataGrid.ItemsSource = rows;
        SectionStatusTextBlock.Text = $"Зарегистрировано источников: {rows.Count}.";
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