using System.Text;
using System.Windows;
using AIRealty.Application.Contracts;

namespace AIRealty.Desktop;

public partial class RecordDetailsWindow : Window
{
    public RecordDetailsWindow(PropertyRecordDetails details)
    {
        InitializeComponent();
        Title = $"AI-REALTY — {details.Title}";
        HeaderTextBlock.Text = details.Title;
        SubHeaderTextBlock.Text =
            $"{(details.ResultKind == "Listing" ? "Объявление" : "Кандидат объекта · не подтверждён")} · " +
            $"{details.SourceName} · {details.Status}" +
            (string.IsNullOrWhiteSpace(details.SourceUrl) ? string.Empty : $" · {details.SourceUrl}");

        FieldsDataGrid.ItemsSource = details.Fields;
        HistoryDataGrid.ItemsSource = details.History
            .Select(x => new
            {
                ObservedUtc = x.ObservedUtc.ToString("yyyy-MM-dd HH:mm:ss"),
                x.Status,
                x.PriceMinor,
                x.CurrencyCode,
                x.PricePeriod,
                x.AreaHundredthsSqm,
                x.Title,
                x.AddressText
            }).ToList();

        ContactsTextBox.Text = FormatContacts(details.Contacts);
        RawPayloadTextBox.Text = string.IsNullOrWhiteSpace(details.RawPayloadJson)
            ? "Исходный payload не сохранён."
            : details.RawPayloadJson;
    }

    private static string FormatContacts(IReadOnlyList<PropertyRecordContact> contacts)
    {
        if (contacts.Count == 0)
            return "Для этой записи сохранённые контакты не найдены.";

        var output = new StringBuilder();
        foreach (var contact in contacts)
        {
            output.AppendLine($"КОНТАКТ: {contact.DisplayName}");
            output.AppendLine($"Компания: {contact.CompanyName ?? "—"}");
            output.AppendLine($"Телефон: {contact.Phone ?? "—"}");
            output.AppendLine($"Email: {contact.Email ?? "—"}");
            output.AppendLine($"Заявленная роль: {contact.Role}");
            output.AppendLine($"Проверка роли/связи: {contact.VerificationStatus}");
            output.AppendLine($"Оценка: {contact.ConfidenceScore?.ToString() ?? "—"} / 1000");
            output.AppendLine("Доказательства:");
            if (contact.Evidence.Count == 0)
            {
                output.AppendLine("  Не сохранены.");
            }
            else
            {
                foreach (var evidence in contact.Evidence)
                {
                    output.AppendLine($"  • {evidence.EvidenceType} | {evidence.VerificationStatus} | {evidence.SourceName ?? "источник не указан"}");
                    output.AppendLine($"    {evidence.EvidenceTitle ?? "Без заголовка"}");
                    output.AppendLine($"    URL: {evidence.EvidenceUrl ?? "—"}");
                    output.AppendLine($"    Фрагмент: {evidence.EvidenceExcerpt ?? "—"}");
                    output.AppendLine($"    Зафиксировано: {evidence.CapturedUtc:O}; проверено: {evidence.CheckedUtc?.ToString("O") ?? "—"}");
                }
            }
            output.AppendLine(new string('—', 72));
        }
        output.AppendLine("Важно: заявленная роль и наличие контакта не означают подтверждённое право собственности.");
        return output.ToString();
    }
}
