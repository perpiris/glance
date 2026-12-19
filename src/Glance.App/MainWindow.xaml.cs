using System.Collections.Specialized;
using System.ComponentModel;

using Glance.App.Controls;
using Glance.App.ViewModels;
using Glance.Core.History;
using Glance.Core.Providers;
using Glance.Core.Settings;
using Glance.Providers.Sqlite;

using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Windows.Storage.Pickers;

using Windows.System;

namespace Glance.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        AppPaths paths = new();
        _settingsStore = new SettingsStore(paths);
        ViewModel = new MainViewModel(
            new SqliteProvider(),
            new ConnectionStore(paths),
            new QueryHistory(paths),
            PickDatabaseFileAsync,
            PickSaveFileAsync,
            AskToEndTransactionAsync);
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        // Connected here and not in XAML: on a clean checkout, `dotnet format` runs before the XAML compiler
        // creates the connection code, and then reports the handlers as unused (IDE0051).
        SchemaTree.Expanding += OnSchemaTreeExpanding;
        SchemaTree.DoubleTapped += OnSchemaTreeDoubleTapped;
        SchemaTree.RightTapped += OnSchemaTreeRightTapped;
        TreeGrip.DragStarted += (_, _) => _treeWidthAtDragStart = TreeColumn.ActualWidth;
        TreeGrip.Dragged += (_, distance) => TreeColumn.Width = new GridLength(ClampTreeWidth(_treeWidthAtDragStart + distance));
        TreeGrip.DragCompleted += (_, _) => _ = SaveTreeWidthAsync();
        RecentMenu.Opening += OnRecentMenuOpening;
        HistoryFlyout.Opening += (_, _) => _ = ViewModel.LoadHistoryAsync();
        HistoryList.ItemClick += OnHistoryItemClick;
        QueryTabs.AddTabButtonClick += (_, _) => _ = ViewModel.NewTabAsync();
        QueryTabs.TabCloseRequested += (sender, args) => _ = ViewModel.CloseTabAsync((QueryTabViewModel)args.Tab.Tag);
        QueryTabs.SelectionChanged += (_, _) => ViewModel.SelectedTab = (QueryTabs.SelectedItem as TabViewItem)?.Tag as QueryTabViewModel;
        AddShortcut(VirtualKey.O, () => ViewModel.OpenCommand.Execute(null));
        AddShortcut(VirtualKey.H, () =>
        {
            if (HistoryButton.IsEnabled)
            {
                HistoryFlyout.ShowAt(HistoryButton);
            }
        });
        AddShortcut(VirtualKey.T, () => _ = ViewModel.NewTabAsync());
        AddShortcut(VirtualKey.W, () =>
        {
            if (ViewModel.SelectedTab is { } tab)
            {
                _ = ViewModel.CloseTabAsync(tab);
            }
        });

        // The tab items are made in code, so each tab keeps its editor and its results while another tab is selected.
        ViewModel.Tabs.CollectionChanged += OnTabsChanged;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        AppWindow.Closing += OnAppWindowClosing;

        _ = ViewModel.LoadRecentAsync();
        _ = LoadTreeWidthAsync();
    }

    private const double MinTreeWidth = 180;
    private const double MaxTreeWidth = 800;

    private readonly SettingsStore _settingsStore;
    private bool _canClose;
    private double _treeWidthAtDragStart;

    public MainViewModel ViewModel { get; }

    private async void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_canClose || !ViewModel.HasOpenTransaction)
        {
            return;
        }

        // The question is asynchronous, so the window stays open first and closes again after the answer.
        args.Cancel = true;
        if (await ViewModel.CloseAllAsync())
        {
            _canClose = true;
            Close();
        }
    }

    private static double ClampTreeWidth(double width)
    {
        return Math.Clamp(width, MinTreeWidth, MaxTreeWidth);
    }

    private async Task LoadTreeWidthAsync()
    {
        try
        {
            AppSettings settings = await _settingsStore.GetAsync(CancellationToken.None);
            TreeColumn.Width = new GridLength(ClampTreeWidth(settings.TreeWidth));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The pane keeps its default width.
        }
    }

    private async Task SaveTreeWidthAsync()
    {
        try
        {
            await _settingsStore.SaveAsync(new AppSettings(TreeColumn.ActualWidth), CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next drag saves it again. The width is not important enough for an error.
        }
    }

    private async Task<TransactionChoice> AskToEndTransactionAsync(string tabHeader)
    {
        ContentDialog dialog = new()
        {
            XamlRoot = Content.XamlRoot,
            Title = $"Commit the changes in {tabHeader}?",
            Content = "The tab has a transaction that is not committed. Roll back undoes all of its changes.",
            PrimaryButtonText = "Commit",
            SecondaryButtonText = "Roll back",
            CloseButtonText = "Cancel",
        };
        return await dialog.ShowAsync() switch
        {
            ContentDialogResult.Primary => TransactionChoice.Commit,
            ContentDialogResult.Secondary => TransactionChoice.Rollback,
            _ => TransactionChoice.Cancel,
        };
    }

    private void AddShortcut(VirtualKey key, Action action)
    {
        KeyboardAccelerator accelerator = new() { Key = key, Modifiers = VirtualKeyModifiers.Control };
        accelerator.Invoked += (_, args) =>
        {
            args.Handled = true;
            action();
        };
        // On the root element, so the shortcut also works while no database is open and the tabs are hidden.
        Content.KeyboardAccelerators.Add(accelerator);
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (QueryTabViewModel tab in e.OldItems?.OfType<QueryTabViewModel>() ?? [])
        {
            if (QueryTabs.TabItems.OfType<TabViewItem>().FirstOrDefault(i => i.Tag == tab) is { } item)
            {
                QueryTabs.TabItems.Remove(item);
            }
        }

        foreach (QueryTabViewModel tab in e.NewItems?.OfType<QueryTabViewModel>() ?? [])
        {
            TabViewItem item = new() { Header = tab.Header, Tag = tab, Content = new QueryTabView(tab) };
            ToolTipService.SetToolTip(item, tab.Database.Profile.DataSource);
            QueryTabs.TabItems.Add(item);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.SelectedTab))
        {
            QueryTabs.SelectedItem = QueryTabs.TabItems.OfType<TabViewItem>().FirstOrDefault(i => i.Tag == ViewModel.SelectedTab);
        }
    }

    private void OnHistoryItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is HistoryItem item)
        {
            HistoryFlyout.Hide();
            _ = ViewModel.OpenFromHistoryAsync(item.Entry);
        }
    }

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
        if (e.OriginalSource is FrameworkElement { DataContext: SchemaNodeViewModel { SchemaObject: not null } node })
        {
            e.Handled = true;
            _ = ViewModel.OpenTableAsync(node);
        }
    }

    private void OnSchemaTreeRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        // Only the root node of a database has a menu.
        if (e.OriginalSource is not FrameworkElement { DataContext: SchemaNodeViewModel { Database: { } database } } element)
        {
            return;
        }

        e.Handled = true;
        MenuFlyout menu = new();
        AddMenuItem(menu, "New query", () => _ = ViewModel.NewTabAsync(database));
        AddMenuItem(menu, "Export schema…", () => _ = ViewModel.ExportSchemaAsync(database));
        menu.Items.Add(CreateColorMenu(database));
        menu.Items.Add(new MenuFlyoutSeparator());
        AddMenuItem(menu, "Close database", () => _ = ViewModel.CloseDatabaseAsync(database));
        menu.ShowAt(element, e.GetPosition(element));
    }

    private MenuFlyoutSubItem CreateColorMenu(DatabaseViewModel database)
    {
        MenuFlyoutSubItem colors = new() { Text = "Color" };
        foreach (ConnectionColor color in Enum.GetValues<ConnectionColor>())
        {
            RadioMenuFlyoutItem item = new() { Text = color.ToString(), IsChecked = color == database.Color };
            item.Click += (_, _) => _ = ViewModel.SetColorAsync(database, color);
            colors.Items.Add(item);
        }

        return colors;
    }

    private static void AddMenuItem(MenuFlyout menu, string text, Action action)
    {
        MenuFlyoutItem item = new() { Text = text };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }
}