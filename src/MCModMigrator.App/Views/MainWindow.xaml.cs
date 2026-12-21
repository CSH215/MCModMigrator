using System.Windows;
using MCModMigrator.App.Services;
using MCModMigrator.App.ViewModels;

namespace MCModMigrator.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();

        _viewModel = AppServices.CreateMainViewModel();
        DataContext = _viewModel;

        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;

        _viewModel.ShowRedLineNoticeIfNeeded();
        await _viewModel.InitializeAsync();
    }
}
