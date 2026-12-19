using Glance.App.ViewModels;
using Glance.Providers.Sqlite;

using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.Windows.Storage.Pickers;

using Windows.System;
using Windows.UI.Core;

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

    private void OnEditorPreviewKeyDown(object _, KeyRoutedEventArgs e)
    {
        bool isControlDown = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);
        if (e.Key == VirtualKey.Enter && isControlDown)
        {
            // Without this, the TextBox also adds a new line.
            e.Handled = true;
            if (ViewModel.RunCommand.CanExecute(null))
            {
                ViewModel.RunCommand.Execute(null);
            }
        }
    }

    private void OnEditorSelectionChanged(object sender, RoutedEventArgs e)
    {
        ViewModel.SelectedSql = Editor.SelectedText;
    }
}