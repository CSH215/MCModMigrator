using System.Windows;

namespace MCModMigrator.App.Views;

public partial class TextInputWindow : Window
{
    public TextInputWindow(string title, string prompt, string initialValue = "")
    {
        InitializeComponent();

        Title = title;
        PromptText.Text = prompt;
        InputBox.Text = initialValue;
        Loaded += (_, _) =>
        {
            InputBox.Focus();
            InputBox.SelectAll();
        };
    }

    public string InputText => InputBox.Text;

    private void OnOkClick(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
