using Glance.App.ViewModels;
using Glance.Core.Providers;
using Glance.Core.Settings;
using Glance.Providers.Sqlite;

using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Windows.Storage.Pickers;

using Windows.System;
using Windows.UI.Core;

namespace Glance.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        ViewModel = new MainViewModel(new SqliteProvider(), new ConnectionStore(new AppPaths()), PickDatabaseFileAsync, PickSaveFileAsync);
        InitializeComponent();

        // Connected here and not in XAML: on a clean checkout, `dotnet format` runs before the XAML compiler
        // creates the connection code, and then reports the handlers as unused (IDE0051).
        Editor.PreviewKeyDown += OnEditorPreviewKeyDown;
        Editor.SqlChanged += (_, _) => ViewModel.Sql = Editor.Text;
        Editor.SelectionChanged += OnEditorSelectionChanged;
        SchemaTree.Expanding += OnSchemaTreeExpanding;
        SchemaTree.DoubleTapped += OnSchemaTreeDoubleTapped;
        RecentMenu.Opening += OnRecentMenuOpening;

        _ = ViewModel.LoadRecentAsync();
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

    private async Task<string?> PickSaveFileAsync(string suggestedName, IReadOnlyList<FileTypeChoice> choices)
    {
        FileSavePicker picker = new(AppWindow.Id)
        {
            SuggestedFileName = suggestedName,
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
        };
        // The first choice is the default. The extension selects the format of the export.
        foreach (FileTypeChoice choice in choices)
        {
            picker.FileTypeChoices.Add(choice.Label, [choice.Extension]);
        }

        PickFileResult? result = await picker.PickSaveFileAsync();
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

    private void OnRecentMenuOpening(object? sender, object e)
    {
        // A MenuFlyout has no ItemsSource, so the items are made each time the menu opens.
        RecentMenu.Items.Clear();
        foreach (ConnectionProfile profile in ViewModel.RecentConnections)
        {
            MenuFlyoutItem item = new() { Text = profile.Name };
            ToolTipService.SetToolTip(item, profile.DataSource);
            item.Click += (_, _) => _ = ViewModel.OpenRecentAsync(profile);
            RecentMenu.Items.Add(item);
        }

        if (RecentMenu.Items.Count == 0)
        {
            RecentMenu.Items.Add(new MenuFlyoutItem { Text = "No recent files", IsEnabled = false });
        }
    }

    private void OnSchemaTreeExpanding(TreeView sender, TreeViewExpandingEventArgs args)
    {
        if (args.Item is SchemaNodeViewModel node)
        {
            _ = node.LoadChildrenAsync();
        }
    }

    private void OnSchemaTreeDoubleTapped(object _, DoubleTappedRoutedEventArgs e)
    {
        // In the item template, the data context of each element is its node.
        if (e.OriginalSource is FrameworkElement { DataContext: SchemaNodeViewModel { SchemaObject: { } schemaObject } })
        {
            e.Handled = true;
            _ = ViewModel.OpenTableAsync(schemaObject);
        }
    }

    private void OnEditorSelectionChanged(object sender, RoutedEventArgs e)
    {
        ViewModel.SelectedSql = Editor.SelectedSql;
    }
}