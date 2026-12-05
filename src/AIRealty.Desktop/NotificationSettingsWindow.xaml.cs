using System.Windows;
using AIRealty.Application.Contracts;
using AIRealty.Desktop;

namespace AIRealty.Desktop;

public partial class NotificationSettingsWindow : Window
{
    private readonly IDesktopNotificationService _notificationService;
    private readonly IWindowsAppNotificationSender _notificationSender;

    public NotificationSettingsWindow(
        IDesktopNotificationService notificationService,
        IWindowsAppNotificationSender notificationSender)
    {
        _notificationService = notificationService;
        _notificationSender = notificationSender;
        InitializeComponent();
        Loaded += async (_, _) => await LoadPreferencesAsync();
    }

    private async Task LoadPreferencesAsync()
    {
        try
        {
            var preferences = await _notificationService.GetPreferencesAsync();
            NotificationsEnabledCheckBox.IsChecked = preferences.IsEnabled;
            ViewingRemindersCheckBox.IsChecked = preferences.ViewingRemindersEnabled;
            TaskDeadlinesCheckBox.IsChecked = preferences.TaskDeadlinesEnabled;
            NotificationStatusTextBlock.Text = "Настройки загружены.";
        }
        catch (Exception exception)
        {
            NotificationStatusTextBlock.Text = $"Не удалось загрузить настройки: {exception.Message}";
        }
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _notificationService.UpdatePreferencesAsync(new DesktopNotificationPreferences(
                NotificationsEnabledCheckBox.IsChecked == true,
                ViewingRemindersCheckBox.IsChecked == true,
                TaskDeadlinesCheckBox.IsChecked == true));
            NotificationStatusTextBlock.Text = "Настройки сохранены.";
        }
        catch (Exception exception)
        {
            NotificationStatusTextBlock.Text = $"Не удалось сохранить настройки: {exception.Message}";
            MessageBox.Show(exception.Message, "Уведомления", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void TestNotificationButton_Click(object sender, RoutedEventArgs e)
    {
        var sent = _notificationSender.TrySend(
            "AI-REALTY · тест уведомлений",
            "Системные уведомления Windows настроены и доступны приложению.");
        NotificationStatusTextBlock.Text = sent
            ? "Тестовое уведомление передано Windows. Если оно не появилось, проверьте системные настройки уведомлений."
            : "Windows не приняла уведомление. Проверьте поддержку Windows App Runtime и системные настройки.";
    }
}
