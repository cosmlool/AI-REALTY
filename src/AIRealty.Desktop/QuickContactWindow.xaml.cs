using System.Windows;
using System.Windows.Controls;
using AIRealty.Application.Contracts;

namespace AIRealty.Desktop;

public partial class QuickContactWindow : Window
{
    public ContactCreateInput? CreatedContact { get; private set; }

    public QuickContactWindow()
    {
        InitializeComponent();
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(DisplayNameTextBox.Text))
        {
            MessageBox.Show("Укажите имя или название контакта.", "Новый клиент",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var type = ContactTypeComboBox.SelectedItem is ComboBoxItem item
            ? item.Tag?.ToString() ?? "Unknown"
            : "Unknown";

        CreatedContact = new ContactCreateInput(
            DisplayNameTextBox.Text.Trim(),
            EmptyToNull(CompanyNameTextBox.Text),
            EmptyToNull(PhoneTextBox.Text),
            EmptyToNull(EmailTextBox.Text),
            type);
        DialogResult = true;
    }

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
