using System.Windows;

namespace MCModMigrator.App.Views;

public partial class PlanWindow : Window
{
    public PlanWindow()
    {
        InitializeComponent();
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
