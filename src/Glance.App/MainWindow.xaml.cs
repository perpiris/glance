using Glance.App.ViewModels;
using Glance.Providers.Sqlite;

using Microsoft.UI.Xaml;
using Microsoft.Windows.Storage.Pickers;

namespace Glance.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        ViewModel = new MainViewModel(new SqliteProvider(), PickDatabaseFileAsync);
        InitializeComponent();
    }

    public MainViewModel ViewModel { get; }

    private async Task<string?> PickDatabaseFileAsync()
    {
        FileOpenPicker picker = new(AppWindow.Id)
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
        };
        picker.FileTypeFilter.Add(".db");
        picker.FileTypeFilter.Add(".sqlite");
        picker.FileTypeFilter.Add(".sqlite3");
        picker.FileTypeFilter.Add("*");

        PickFileResult? result = await picker.PickSingleFileAsync();
        return result?.Path;
    }
}