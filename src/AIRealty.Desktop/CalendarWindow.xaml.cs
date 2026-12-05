using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AIRealty.Application.Contracts;
using AIRealty.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace AIRealty.Desktop;

public partial class CalendarWindow : Window
{
    private readonly IDealRequestOfferService _offerService;
    private readonly IPropertyRecordDetailsService _detailsService;
    private readonly IServiceScopeFactory _scopeFactory;
    private DateTime _currentDate = DateTime.Today;
    private bool _isWeekView = true;
    private bool _isLoading;

    public CalendarWindow(
        IDealRequestOfferService offerService,
        IPropertyRecordDetailsService detailsService,
        IServiceScopeFactory scopeFactory)
    {
        _offerService = offerService;
        _detailsService = detailsService;
        _scopeFactory = scopeFactory;
        InitializeComponent();
        CalendarDatePicker.SelectedDate = _currentDate;
        Loaded += async (_, _) => await LoadCalendarAsync();
    }

    private async Task LoadCalendarAsync()
    {
        if (_isLoading)
            return;

        _isLoading = true;
        try
        {
            var startDate = _currentDate.Date;
            if (_isWeekView)
                startDate = startDate.AddDays(-(((int)startDate.DayOfWeek + 6) % 7));

            var endDate = _isWeekView ? startDate.AddDays(7) : startDate.AddDays(1);
            var localStart = DateTime.SpecifyKind(startDate, DateTimeKind.Unspecified);
            var localEnd = DateTime.SpecifyKind(endDate, DateTimeKind.Unspecified);
            var fromUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localStart, TimeZoneInfo.Local), TimeSpan.Zero);
            var toUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localEnd, TimeZoneInfo.Local), TimeSpan.Zero);

            PeriodTextBlock.Text = _isWeekView
                ? $"{startDate:dd.MM.yyyy} — {endDate.AddDays(-1):dd.MM.yyyy}"
                : startDate.ToString("dddd, dd MMMM yyyy", CultureInfo.GetCultureInfo("ru-RU"));

            CalendarStatusTextBlock.Text = "Загрузка календаря…";
            var events = await _offerService.GetCalendarAsync(fromUtc, toUtc);
            var selectedType = (EventTypeComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "All";
            var filtered = events.Where(x => selectedType == "All" || x.EventType == selectedType).ToList();

            var calendarRows = filtered.Select(x => new CalendarGridRow(
                x.OfferId,
                x.DealRequestId,
                x.ResultKind,
                x.RecordId,
                x.Title,
                x.RequestTitle,
                x.ClientName,
                x.PropertyTitle ?? "Без названия",
                x.Status,
                StatusDisplay(x.Status),
                x.EventType,
                EventTypeDisplay(x.EventType),
                x.OccurredUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm"),
                x.Address ?? "—",
                x.OccurredUtc)).ToList();
            var calendarView = CollectionViewSource.GetDefaultView(calendarRows);
            calendarView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CalendarGridRow.DateGroup)));
            CalendarDataGrid.ItemsSource = calendarView;

            var viewings = filtered.Count(x => x.EventType == "Viewing");
            var reminders = filtered.Count(x => x.EventType == "Reminder");
            var tasks = filtered.Count(x => x.EventType == "Task");
            SummaryTextBlock.Text = $"Просмотры: {viewings} · Напоминания: {reminders} · Задачи: {tasks}";
            CalendarStatusTextBlock.Text = filtered.Count == 0
                ? "На выбранный период событий нет."
                : $"Событий: {filtered.Count}. Время показано по часовому поясу компьютера.";
        }
        catch (Exception exception)
        {
            CalendarStatusTextBlock.Text = $"Не удалось загрузить календарь: {exception.Message}";
        }
        finally
        {
            _isLoading = false;
        }
    }

    private async void PreviousPeriodButton_Click(object sender, RoutedEventArgs e)
    {
        _currentDate = _currentDate.AddDays(_isWeekView ? -7 : -1);
        CalendarDatePicker.SelectedDate = _currentDate;
        await LoadCalendarAsync();
    }

    private async void NextPeriodButton_Click(object sender, RoutedEventArgs e)
    {
        _currentDate = _currentDate.AddDays(_isWeekView ? 7 : 1);
        CalendarDatePicker.SelectedDate = _currentDate;
        await LoadCalendarAsync();
    }

    private async void TodayButton_Click(object sender, RoutedEventArgs e)
    {
        _currentDate = DateTime.Today;
        CalendarDatePicker.SelectedDate = _currentDate;
        await LoadCalendarAsync();
    }

    private async void DayViewButton_Click(object sender, RoutedEventArgs e)
    {
        _isWeekView = false;
        await LoadCalendarAsync();
    }

    private async void WeekViewButton_Click(object sender, RoutedEventArgs e)
    {
        _isWeekView = true;
        await LoadCalendarAsync();
    }

    private async void CalendarDatePicker_SelectedDateChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (CalendarDatePicker.SelectedDate is DateTime date)
        {
            _currentDate = date.Date;
            if (IsLoaded)
                await LoadCalendarAsync();
        }
    }

    private async void EventTypeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded)
            await LoadCalendarAsync();
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await LoadCalendarAsync();

    private void OpenRequestButton_Click(object sender, RoutedEventArgs e)
    {
        if (CalendarDataGrid.SelectedItem is not CalendarGridRow selected)
        {
            MessageBox.Show("Выберите событие календаря.", "Календарь",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        using var scope = _scopeFactory.CreateScope();
        var window = scope.ServiceProvider.GetRequiredService<DealRequestsWindow>();
        window.InitialDealRequestId = selected.DealRequestId;
        window.InitialOfferId = selected.OfferId;
        window.Owner = this;
        window.ShowDialog();
    }

    private async void OpenPropertyButton_Click(object sender, RoutedEventArgs e)
    {
        if (CalendarDataGrid.SelectedItem is not CalendarGridRow selected)
        {
            MessageBox.Show("Выберите событие календаря.", "Календарь",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var details = await _detailsService.GetAsync(selected.ResultKind, selected.RecordId);
            if (details is null)
            {
                MessageBox.Show("Объект больше не найден в базе.", "Карточка объекта",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            new RecordDetailsWindow(details) { Owner = this }.ShowDialog();
        }
        catch (Exception exception)
        {
            MessageBox.Show($"Не удалось открыть карточку объекта: {exception.Message}", "AI-REALTY",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string EventTypeDisplay(string type) => type switch
    {
        "Viewing" => "Просмотр",
        "Reminder" => "Напоминание",
        "Task" => "Задача",
        _ => type
    };

    private static string StatusDisplay(string status) => status switch
    {
        "New" => "Новое",
        "Proposed" => "Предложено",
        "Contacted" => "Связались",
        "ViewingScheduled" => "Просмотр назначен",
        "Viewed" => "Просмотрено",
        "Rejected" => "Отказ",
        "Deal" => "Сделка",
        _ => status
    };

    private sealed record CalendarGridRow(
        long OfferId,
        long DealRequestId,
        string ResultKind,
        long RecordId,
        string Title,
        string RequestTitle,
        string ClientName,
        string PropertyTitle,
        string Status,
        string StatusDisplay,
        string EventType,
        string EventTypeDisplay,
        string DateDisplay,
        string Address,
        DateTimeOffset OccurredUtc)
    {
        public string DateGroup => OccurredUtc.ToLocalTime()
            .ToString("dddd, dd MMMM yyyy", CultureInfo.GetCultureInfo("ru-RU"));
    }
}
