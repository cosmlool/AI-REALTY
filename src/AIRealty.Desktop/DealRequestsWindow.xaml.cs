using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Collections.ObjectModel;
using AIRealty.Application.Contracts;
using AIRealty.Application.Services;

namespace AIRealty.Desktop;

public partial class DealRequestsWindow : Window
{
    private readonly IDealRequestWorkspaceService _workspaceService;
    private readonly IDealRequestMatchingService _matchingService;
    private readonly IPropertyRecordDetailsService _detailsService;
    private readonly IDealRequestOfferService _offerService;
    private readonly ObservableCollection<LocationDraft> _locationZones = [];
    private readonly DispatcherTimer _actionQueueTimer = new() { Interval = TimeSpan.FromMinutes(1) };

    public long? InitialDealRequestId { get; set; }
    public long? InitialOfferId { get; set; }

    public DealRequestsWindow(
        IDealRequestWorkspaceService workspaceService,
        IDealRequestMatchingService matchingService,
        IPropertyRecordDetailsService detailsService,
        IDealRequestOfferService offerService)
    {
        _workspaceService = workspaceService;
        _matchingService = matchingService;
        _detailsService = detailsService;
        _offerService = offerService;
        InitializeComponent();
        LocationZonesListBox.ItemsSource = _locationZones;
        _actionQueueTimer.Tick += ActionQueueTimer_Tick;
        Loaded += Window_Loaded;
        Closed += (_, _) => _actionQueueTimer.Stop();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        await RefreshClientsAsync();
        await RefreshRequestsAsync();
        await RefreshActionQueueAsync();
        if (InitialDealRequestId is long requestId)
        {
            var request = RequestsDataGrid.Items.Cast<RequestGridRow>().FirstOrDefault(x => x.Id == requestId);
            if (request is not null)
            {
                RequestsDataGrid.SelectedItem = request;
                await RefreshOffersAsync(request.Id);
                if (InitialOfferId is long offerId)
                    OffersDataGrid.SelectedItem = OffersDataGrid.Items.Cast<OfferGridRow>().FirstOrDefault(x => x.Id == offerId);
            }
        }
        _actionQueueTimer.Start();
    }

    private async Task RefreshClientsAsync(long? selectId = null)
    {
        var clients = await _workspaceService.GetClientsAsync();
        ClientComboBox.ItemsSource = clients;
        ClientComboBox.SelectedItem = selectId.HasValue
            ? clients.FirstOrDefault(x => x.Id == selectId.Value)
            : clients.FirstOrDefault();
    }

    private async Task RefreshRequestsAsync()
    {
        var requests = await _workspaceService.GetRequestsAsync();
        RequestsDataGrid.ItemsSource = requests.Select(x => new RequestGridRow(
            x.Id,
            x.Title,
            string.IsNullOrWhiteSpace(x.CompanyName) ? x.ClientName : $"{x.ClientName} · {x.CompanyName}",
            DealTypeDisplay(x.DealType),
            PropertyTypeDisplay(x.PropertyType),
            x.Status)).ToList();
        WorkspaceStatusTextBlock.Text = $"Заявок: {requests.Count}";
        if (RequestsDataGrid.SelectedItem is RequestGridRow selected)
            await RefreshOffersAsync(selected.Id);
    }

    private async void AddClientButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new QuickContactWindow { Owner = this };
        if (dialog.ShowDialog() != true || dialog.CreatedContact is null)
            return;

        try
        {
            var client = await _workspaceService.CreateClientAsync(dialog.CreatedContact);
            await RefreshClientsAsync(client.Id);
            WorkspaceStatusTextBlock.Text = "Клиент добавлен";
        }
        catch (Exception exception)
        {
            MessageBox.Show($"Не удалось сохранить клиента: {exception.Message}", "AI-REALTY",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void AddLocationButton_Click(object sender, RoutedEventArgs e)
    {
        var region = EmptyToNull(RequestRegionTextBox.Text);
        var city = EmptyToNull(RequestCityTextBox.Text);
        var district = EmptyToNull(RequestDistrictTextBox.Text);
        var address = EmptyToNull(RequestAddressTextBox.Text);
        if (region is null && city is null && district is null && address is null)
        {
            MessageBox.Show("Укажите хотя бы один географический критерий.", "Геозона",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _locationZones.Add(new LocationDraft(
            GetComboValue(LocationModeComboBox) ?? "Include",
            region, city, district, address));
        RequestCityTextBox.Clear();
        RequestDistrictTextBox.Clear();
        RequestAddressTextBox.Clear();
        LocationZonesListBox.SelectedIndex = _locationZones.Count - 1;
    }

    private void RemoveLocationButton_Click(object sender, RoutedEventArgs e)
    {
        if (LocationZonesListBox.SelectedItem is LocationDraft selected)
            _locationZones.Remove(selected);
    }

    private async void CreateRequestButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ClientComboBox.SelectedItem is not ClientOption client)
                throw new FormatException("Сначала выберите или добавьте клиента.");

            var budgetMin = ParseScaled(BudgetMinTextBox.Text, "Минимальный бюджет");
            var budgetMax = ParseScaled(BudgetMaxTextBox.Text, "Максимальный бюджет");
            var areaMin = ParseScaled(AreaMinTextBox.Text, "Минимальная площадь");
            var areaMax = ParseScaled(AreaMaxTextBox.Text, "Максимальная площадь");
            ValidateRange(budgetMin, budgetMax, "Бюджет");
            ValidateRange(areaMin, areaMax, "Площадь");

            var requestId = await _workspaceService.CreateRequestAsync(new DealRequestCreateInput(
                client.Id,
                RequestTitleTextBox.Text,
                GetComboValue(RequestDealTypeComboBox) ?? "Rent",
                GetComboValue(RequestPropertyTypeComboBox),
                budgetMin,
                budgetMax,
                "RUB",
                GetComboValue(PricePeriodComboBox) ?? "Month",
                areaMin,
                areaMax,
                EmptyToNull(RequirementsTextBox.Text),
                GetComboValue(LocationModeComboBox) ?? "Include",
                _locationZones.Count > 0 ? null : EmptyToNull(RequestRegionTextBox.Text),
                _locationZones.Count > 0 ? null : EmptyToNull(RequestCityTextBox.Text),
                _locationZones.Count > 0 ? null : EmptyToNull(RequestDistrictTextBox.Text),
                _locationZones.Count > 0 ? null : EmptyToNull(RequestAddressTextBox.Text),
                _locationZones.Select(x => new DealRequestLocationInput(
                    x.MatchMode, x.Region, x.City, x.District, x.AddressText)).ToList()));

            await RefreshRequestsAsync();
            RequestsDataGrid.SelectedItem = RequestsDataGrid.Items
                .Cast<RequestGridRow>().FirstOrDefault(x => x.Id == requestId);
            WorkspaceStatusTextBlock.Text = $"Заявка #{requestId} создана";
            MatchSummaryTextBlock.Text = "Заявка создана. Нажмите «Подобрать объекты».";
            _locationZones.Clear();
            MatchesDataGrid.ItemsSource = null;
        }
        catch (FormatException exception)
        {
            MessageBox.Show(exception.Message, "Проверьте поля заявки",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception exception)
        {
            MessageBox.Show($"Не удалось создать заявку: {exception.Message}", "AI-REALTY",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void RefreshRequestsButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await RefreshRequestsAsync();
            WorkspaceStatusTextBlock.Text = "Список обновлён";
        }
        catch (Exception exception)
        {
            MessageBox.Show($"Не удалось загрузить заявки: {exception.Message}", "AI-REALTY",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void MatchButton_Click(object sender, RoutedEventArgs e)
    {
        if (RequestsDataGrid.SelectedItem is not RequestGridRow request)
        {
            MessageBox.Show("Выберите заявку в списке.", "Подбор объектов",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            WorkspaceStatusTextBlock.Text = "Подбираем объекты…";
            MatchesDataGrid.IsEnabled = false;
            var minimumScore = ParseInteger(MinimumScoreTextBox.Text, "Минимальный балл", 0, 1000);
            var result = await _matchingService.MatchAsync(request.Id,
                new DealRequestMatchFilter
                {
                    Page = 1,
                    PageSize = 100,
                    MinimumScore = minimumScore,
                    SourceName = EmptyToNull(SourceFilterTextBox.Text),
                    ResultKind = GetComboValue(ResultKindFilterComboBox),
                    SortBy = GetComboValue(SortByComboBox) ?? "Score"
                });

            MatchesDataGrid.ItemsSource = result.Items.Select(x => new MatchGridRow(
                x.ResultKind,
                x.RecordId,
                x.Score,
                x.ResultKind == "Listing" ? "Объявление" : "Объект · не подтверждён",
                x.Title ?? "Без названия",
                x.SourceName,
                string.Join(" / ", new[] { x.City, x.District }.Where(v => !string.IsNullOrWhiteSpace(v))),
                FormatPrice(x.PriceMinor, x.CurrencyCode, x.PricePeriod),
                x.AreaHundredthsSqm.HasValue
                    ? $"{(x.AreaHundredthsSqm.Value / 100m).ToString("N2", CultureInfo.GetCultureInfo("ru-RU"))} м²"
                    : "—",
                x.MatchReasons.Count == 0 ? "—" : string.Join("; ", x.MatchReasons),
                x.MissingCriteria.Count == 0 ? "—" : string.Join("; ", x.MissingCriteria),
                x.SourceUrl ?? string.Empty)).ToList();

            MatchSummaryTextBlock.Text =
                $"Заявка «{request.Title}»: найдено {result.TotalCount}. Показано: {result.Items.Count}.";
            WorkspaceStatusTextBlock.Text = "Подбор завершён";
            await RefreshOffersAsync(request.Id);
        }
        catch (Exception exception)
        {
            MessageBox.Show($"Не удалось подобрать объекты: {exception.Message}", "AI-REALTY",
                MessageBoxButton.OK, MessageBoxImage.Error);
            WorkspaceStatusTextBlock.Text = "Ошибка подбора";
        }
        finally
        {
            MatchesDataGrid.IsEnabled = true;
        }
    }

    private async Task RefreshOffersAsync(long requestId)
    {
        var offers = await _offerService.GetOffersAsync(requestId);
        OffersDataGrid.ItemsSource = offers.Select(x => new OfferGridRow(
            x.Id, x.DealRequestId, x.ResultKind, x.RecordId, x.Status,
            x.Title ?? "Без названия", x.SourceName ?? "—",
            x.SavedUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm"),
            StatusDisplay(x.Status),
            x.ViewingUtc?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "—",
            x.NextActionText ?? "—")).ToList();
    }

    private async void ActionQueueTimer_Tick(object? sender, EventArgs e)
    {
        try { await RefreshActionQueueAsync(); }
        catch (Exception exception) { WorkspaceStatusTextBlock.Text = $"Не удалось обновить напоминания: {exception.Message}"; }
    }

    private async Task RefreshActionQueueAsync()
    {
        var items = await _offerService.GetActionQueueAsync(
            GetComboValue(ActionStatusFilterComboBox),
            OverdueOnlyCheckBox.IsChecked == true);
        var now = DateTimeOffset.UtcNow;
        ActionQueueDataGrid.ItemsSource = items.Select(x => new ActionQueueGridRow(
            x.OfferId, x.DealRequestId, x.RequestTitle, x.ClientName,
            x.PropertyTitle ?? "Без названия", x.Status, StatusDisplay(x.Status),
            x.ViewingUtc?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "—",
            x.NextActionText,
            x.NextActionDueUtc?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "—",
            x.ReminderUtc?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "—",
            (x.NextActionDueUtc.HasValue && !x.NextActionCompletedUtc.HasValue && x.NextActionDueUtc < now) ||
            (x.ReminderUtc.HasValue && x.ReminderUtc < now && x.ViewingUtc > now))).ToList();
        var overdueCount = ((IEnumerable<ActionQueueGridRow>)ActionQueueDataGrid.ItemsSource)
            .Count(x => x.IsOverdue);
        WorkspaceStatusTextBlock.Text = overdueCount > 0
            ? $"В работе: {items.Count}. Просрочено: {overdueCount}"
            : $"В работе: {items.Count}. Просроченных задач нет";
    }

    private async void ScheduleViewingButton_Click(object sender, RoutedEventArgs e)
    {
        if (OffersDataGrid.SelectedItem is not OfferGridRow offer)
        {
            MessageBox.Show("Выберите предложение, для которого назначается просмотр.", "Просмотр",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var viewing = ParseLocalDateTime(ViewingDatePicker, ViewingTimeTextBox, "Время просмотра");
            DateTimeOffset? reminder = null;
            if (ReminderDatePicker.SelectedDate.HasValue || !string.IsNullOrWhiteSpace(ReminderTimeTextBox.Text))
                reminder = ParseLocalDateTime(ReminderDatePicker, ReminderTimeTextBox, "Время напоминания");

            await _offerService.ScheduleViewingAsync(
                offer.Id, viewing, EmptyToNull(ViewingAddressTextBox.Text), reminder);
            await RefreshOffersAsync(offer.DealRequestId);
            await RefreshActionQueueAsync();
            WorkspaceStatusTextBlock.Text = "Просмотр назначен, напоминание добавлено в контроль задач";
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Назначение просмотра",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void SetNextActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (OffersDataGrid.SelectedItem is not OfferGridRow offer)
        {
            MessageBox.Show("Выберите предложение.", "Следующее действие",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var due = ParseLocalDateTime(NextActionDatePicker, NextActionTimeTextBox, "Срок следующего действия");
            await _offerService.SetNextActionAsync(offer.Id, NextActionTextBox.Text, due);
            NextActionTextBox.Clear();
            await RefreshOffersAsync(offer.DealRequestId);
            await RefreshActionQueueAsync();
            WorkspaceStatusTextBlock.Text = "Следующее действие поставлено в контроль задач";
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Следующее действие",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void CompleteNextActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (OffersDataGrid.SelectedItem is not OfferGridRow offer)
        {
            MessageBox.Show("Выберите предложение.", "Завершение задачи",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            await _offerService.CompleteNextActionAsync(offer.Id, EmptyToNull(OfferNoteTextBox.Text));
            OfferNoteTextBox.Clear();
            await RefreshOffersAsync(offer.DealRequestId);
            await RefreshActionQueueAsync();
            WorkspaceStatusTextBlock.Text = "Следующее действие отмечено выполненным";
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Завершение задачи",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void RefreshActionQueueButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await RefreshActionQueueAsync();
        }
        catch (Exception exception)
        {
            MessageBox.Show($"Не удалось обновить список задач: {exception.Message}", "Контроль задач",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void OpenActionQueueItemButton_Click(object sender, RoutedEventArgs e)
    {
        if (ActionQueueDataGrid.SelectedItem is not ActionQueueGridRow selected)
        {
            MessageBox.Show("Выберите задачу в контрольном списке.", "Контроль задач",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var request = RequestsDataGrid.Items.Cast<RequestGridRow>()
            .FirstOrDefault(x => x.Id == selected.DealRequestId);
        if (request is null)
        {
            await RefreshRequestsAsync();
            request = RequestsDataGrid.Items.Cast<RequestGridRow>()
                .FirstOrDefault(x => x.Id == selected.DealRequestId);
        }

        if (request is null)
        {
            MessageBox.Show("Заявка не найдена или архивирована.", "Контроль задач",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        RequestsDataGrid.SelectedItem = request;
        await RefreshOffersAsync(request.Id);
        OffersDataGrid.SelectedItem = OffersDataGrid.Items.Cast<OfferGridRow>()
            .FirstOrDefault(x => x.Id == selected.OfferId);
    }

    private static DateTimeOffset ParseLocalDateTime(DatePicker datePicker, TextBox timeTextBox, string fieldName)
    {
        if (!datePicker.SelectedDate.HasValue)
            throw new FormatException($"{fieldName}: выберите дату.");
        if (!TimeOnly.TryParseExact(timeTextBox.Text?.Trim(), "HH:mm",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            throw new FormatException($"{fieldName}: укажите время в формате ЧЧ:ММ.");

        var local = DateTime.SpecifyKind(datePicker.SelectedDate.Value.Date.Add(time.ToTimeSpan()), DateTimeKind.Unspecified);
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local)).ToUniversalTime();
    }

    private async void SaveOfferButton_Click(object sender, RoutedEventArgs e)
    {
        if (RequestsDataGrid.SelectedItem is not RequestGridRow request ||
            MatchesDataGrid.SelectedItem is not MatchGridRow match)
        {
            MessageBox.Show("Выберите заявку и результат подбора.", "Предложения",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var id = await _offerService.SaveAsync(request.Id, match.ResultKind, match.RecordId);
            await RefreshOffersAsync(request.Id);
            OffersDataGrid.SelectedItem = OffersDataGrid.Items.Cast<OfferGridRow>().FirstOrDefault(x => x.Id == id);
            WorkspaceStatusTextBlock.Text = "Объект добавлен в предложения (повтор не создаёт дубликат)";
        }
        catch (Exception exception)
        {
            MessageBox.Show($"Не удалось добавить предложение: {exception.Message}", "Предложения",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void ChangeOfferStatusButton_Click(object sender, RoutedEventArgs e)
    {
        if (OffersDataGrid.SelectedItem is not OfferGridRow offer)
        {
            MessageBox.Show("Выберите предложение в нижней таблице.", "Статус предложения",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var status = GetComboValue(OfferStatusComboBox);
            if (status is null)
                return;
            await _offerService.ChangeStatusAsync(offer.Id, status, EmptyToNull(OfferNoteTextBox.Text));
            OfferNoteTextBox.Clear();
            await RefreshOffersAsync(offer.DealRequestId);
            WorkspaceStatusTextBlock.Text = "Статус предложения обновлён";
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Изменение статуса",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void AddOfferNoteButton_Click(object sender, RoutedEventArgs e)
    {
        if (OffersDataGrid.SelectedItem is not OfferGridRow offer)
        {
            MessageBox.Show("Выберите предложение.", "Заметка",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            await _offerService.AddNoteAsync(offer.Id, OfferNoteTextBox.Text);
            OfferNoteTextBox.Clear();
            WorkspaceStatusTextBlock.Text = "Заметка сохранена в истории";
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Заметка",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void OfferHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        if (OffersDataGrid.SelectedItem is not OfferGridRow offer)
        {
            MessageBox.Show("Выберите предложение.", "История",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var history = await _offerService.GetHistoryAsync(offer.Id);
            var lines = history.Select(x =>
            {
                var status = x.PreviousStatus is null && x.NewStatus is null
                    ? string.Empty
                    : $" [{x.PreviousStatus ?? "—"} → {x.NewStatus ?? "—"}]";
                return $"{x.OccurredUtc.ToLocalTime():dd.MM.yyyy HH:mm} · {x.ActivityType}{status}" +
                       (string.IsNullOrWhiteSpace(x.Note) ? string.Empty : Environment.NewLine + x.Note);
            });
            MessageBox.Show(string.Join(Environment.NewLine + Environment.NewLine, lines),
                "История предложения", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            MessageBox.Show($"Не удалось загрузить историю: {exception.Message}", "История",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string StatusDisplay(string status) => status switch
    {
        "New" => "Новое",
        "Proposed" => "Предложено",
        "Contacted" => "Связались",
        "ViewingScheduled" => "Просмотр назначен",
        "Viewed" => "Просмотр состоялся",
        "Rejected" => "Отказ",
        "Deal" => "Сделка",
        _ => status
    };

    private void OpenMatchSourceButton_Click(object sender, RoutedEventArgs e)
    {
        if (MatchesDataGrid.SelectedItem is not MatchGridRow selected ||
            !Uri.TryCreate(selected.SourceUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            MessageBox.Show("У выбранной записи нет корректной исходной HTTP(S)-ссылки.",
                "Открыть источник", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            MessageBox.Show($"Не удалось открыть источник: {exception.Message}", "AI-REALTY",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void OpenMatchDetailsButton_Click(object sender, RoutedEventArgs e)
    {
        if (MatchesDataGrid.SelectedItem is not MatchGridRow selected)
        {
            MessageBox.Show("Сначала выберите результат подбора.", "Карточка объекта",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var details = await _detailsService.GetAsync(selected.ResultKind, selected.RecordId);
            if (details is null)
            {
                MessageBox.Show("Запись больше не найдена в базе.", "Карточка объекта",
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

    private static int ParseInteger(string? value, string fieldName, int minimum, int maximum)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            !int.TryParse(value, NumberStyles.Integer, CultureInfo.GetCultureInfo("ru-RU"), out parsed))
            throw new FormatException($"{fieldName}: введите целое число от {minimum} до {maximum}.");

        if (parsed < minimum || parsed > maximum)
            throw new FormatException($"{fieldName}: допустимый диапазон — от {minimum} до {maximum}.");

        return parsed;
    }

    private static long? ParseScaled(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var styles = NumberStyles.Number;
        var culture = CultureInfo.GetCultureInfo("ru-RU");
        var parsed = decimal.TryParse(value, styles, culture, out var result) ||
                     decimal.TryParse(value, styles, CultureInfo.InvariantCulture, out result);
        if (!parsed || result < 0)
            throw new FormatException($"{fieldName}: введите неотрицательное число.");

        var scaled = decimal.Round(result * 100m, 0, MidpointRounding.AwayFromZero);
        if (scaled > long.MaxValue)
            throw new FormatException($"{fieldName}: значение слишком большое.");

        return (long)scaled;
    }

    private static void ValidateRange(long? minimum, long? maximum, string fieldName)
    {
        if (minimum.HasValue && maximum.HasValue && minimum.Value > maximum.Value)
            throw new FormatException($"{fieldName}: значение «от» не может быть больше значения «до».");
    }

    private static string? GetComboValue(ComboBox comboBox)
    {
        if (comboBox.SelectedItem is ComboBoxItem item)
            return EmptyToNull(item.Tag?.ToString() ?? item.Content?.ToString());

        return EmptyToNull(comboBox.Text);
    }

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string DealTypeDisplay(string value) => value switch
    {
        "Rent" or "Lease" => "Аренда",
        "Sale" => "Продажа",
        _ => value
    };

    private static string PropertyTypeDisplay(string? value) => value switch
    {
        "Office" => "Офис",
        "Retail" => "Торговое",
        "Warehouse" => "Склад",
        "BusinessCenter" => "Бизнес-центр",
        "Land" => "Участок",
        null or "" => "Любой",
        _ => value
    };

    private static string FormatPrice(long? priceMinor, string? currency, string? period)
    {
        if (!priceMinor.HasValue)
            return "—";

        var price = (priceMinor.Value / 100m).ToString("N0", CultureInfo.GetCultureInfo("ru-RU"));
        var suffix = period switch
        {
            "Month" => " / мес.",
            "Total" => " / всего",
            _ => string.Empty
        };
        return $"{price} {currency ?? "валюта не указана"}{suffix}";
    }

    private sealed record RequestGridRow(
        long Id,
        string Title,
        string ClientName,
        string DealTypeDisplay,
        string PropertyTypeDisplay,
        string Status);

    private sealed record MatchGridRow(
        string ResultKind,
        long RecordId,
        int Score,
        string KindDisplay,
        string Title,
        string SourceName,
        string LocationDisplay,
        string PriceDisplay,
        string AreaDisplay,
        string ReasonsDisplay,
        string MissingDisplay,
        string SourceUrl)
    {
        public string ScoreDisplay => $"{Score}/1000";
    }

    private sealed record ActionQueueGridRow(
        long OfferId,
        long DealRequestId,
        string RequestTitle,
        string ClientName,
        string PropertyTitle,
        string Status,
        string StatusDisplay,
        string ViewingDisplay,
        string? NextActionText,
        string DueDisplay,
        string ReminderDisplay,
        bool IsOverdue);

    private sealed record OfferGridRow(
        long Id,
        long DealRequestId,
        string ResultKind,
        long RecordId,
        string Status,
        string Title,
        string SourceName,
        string SavedDisplay,
        string StatusDisplay,
        string ViewingDisplay,
        string NextActionText);

    private sealed record LocationDraft(
        string MatchMode,
        string? Region,
        string? City,
        string? District,
        string? AddressText)
    {
        public string DisplayText =>
            $"{(MatchMode == "Exclude" ? "Исключить" : "Включить")}: " +
            string.Join(", ", new[] { Region, City, District, AddressText }
                .Where(x => !string.IsNullOrWhiteSpace(x)));
    }
}
