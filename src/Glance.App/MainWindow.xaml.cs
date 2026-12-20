using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Input;

using Glance.App.Controls;
using Glance.App.ViewModels;
using Glance.Core.Agents;
using Glance.Core.History;
using Glance.Core.Mvvm;
using Glance.Core.Providers;
using Glance.Core.Settings;
using Glance.Providers.Sqlite;
using Glance.Providers.SqlServer;

using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.Windows.Storage.Pickers;

namespace Glance.App;

public sealed partial class MainWindow : Window
{
    private const double MinTreeWidth = 180;
    private const double MaxTreeWidth = 800;

    // The Query menu items use the commands of the selected tab. Without a tab, they use this one, which is disabled.
    private static readonly ICommand NoTabCommand = new RelayCommand(() => { }, () => false);

    private readonly AppPaths _paths = new();
    private readonly SettingsStore _settingsStore;
    private AppSettings _settings = AppSettings.Default;
    private bool _canClose;
    private double _treeWidthAtDragStart;
    private QueryTabViewModel? _menuTab;
    private AgentActivityWindow? _activityWindow;

    public MainWindow()
    {
        _settingsStore = new SettingsStore(_paths);
        WindowsCredentialStore credentials = new();
        ViewModel = new MainViewModel(
            [new SqliteProvider(), new SqlServerProvider(credentials)],
            new ConnectionStore(_paths),
            credentials,
            new QueryHistory(_paths),
            PickDatabaseFileAsync,
            AskForSqlServerAsync,
            AskForAgentLoginAsync,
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
        TreeGrip.DragCompleted += (_, _) => SaveSettings(_settings with { TreeWidth = TreeColumn.ActualWidth });
        HistoryFlyout.Opening += (_, _) => _ = ViewModel.LoadHistoryAsync();
        HistoryList.ItemClick += OnHistoryItemClick;
        QueryTabs.AddTabButtonClick += (_, _) => _ = ViewModel.NewTabAsync();
        QueryTabs.TabCloseRequested += (sender, args) => _ = ViewModel.CloseTabAsync((QueryTabViewModel)args.Tab.Tag);
        QueryTabs.SelectionChanged += (_, _) => ViewModel.SelectedTab = (QueryTabs.SelectedItem as TabViewItem)?.Tag as QueryTabViewModel;
        ConnectMenu();

        // The tab items are made in code, so each tab keeps its editor and its results while another tab is selected.
        ViewModel.Tabs.CollectionChanged += OnTabsChanged;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.RecentConnections.CollectionChanged += (_, _) => ShowRecent();
        AppWindow.Closing += OnAppWindowClosing;

        // The app ends when its last window closes, so the Agent Activity window closes with the main window.
        Closed += (_, _) => _activityWindow?.Close();

        ShowRecent();
        ShowTabMenu();
        _ = ViewModel.LoadRecentAsync();
        _ = LoadSettingsAsync();
    }

    public MainViewModel ViewModel { get; }

    private QueryTabView? SelectedTabView => (QueryTabs.SelectedItem as TabViewItem)?.Content as QueryTabView;

    private static double ClampTreeWidth(double width)
    {
        return Math.Clamp(width, MinTreeWidth, MaxTreeWidth);
    }

    private static void AddMenuItem(MenuFlyout menu, string text, Action action)
    {
        MenuFlyoutItem item = new() { Text = text };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    private void ConnectMenu()
    {
        CloseDatabaseItem.Click += (_, _) =>
        {
            if (ViewModel.SelectedTab is { } tab)
            {
                _ = ViewModel.CloseDatabaseAsync(tab.Database);
            }
        };
        foreach (ConnectionColor color in Enum.GetValues<ConnectionColor>())
        {
            RadioMenuFlyoutItem item = new() { Text = color.ToString(), Tag = color, GroupName = "Color" };
            item.Click += (_, _) =>
            {
                if (ViewModel.SelectedTab is { } tab)
                {
                    _ = ViewModel.SetColorAsync(tab.Database, color);
                }
            };
            ColorMenu.Items.Add(item);
        }

        ExposeItem.Click += async (_, _) =>
        {
            if (ViewModel.SelectedTab is { } tab)
            {
                await ViewModel.SetExposedAsync(tab.Database, ExposeItem.IsChecked);

                // A click checks the item, also when Glance refuses the agent login and nothing changes.
                ExposeItem.IsChecked = tab.Database.IsExposed;
            }
        };

        ExitItem.Click += async (_, _) =>
        {
            if (await ViewModel.CloseAllAsync())
            {
                _canClose = true;
                Close();
            }
        };

        // The Edit menu acts on the editor of the selected tab.
        UndoItem.Click += (_, _) => SelectedTabView?.SqlEditor.Undo();
        RedoItem.Click += (_, _) => SelectedTabView?.SqlEditor.Redo();
        CutItem.Click += (_, _) => SelectedTabView?.SqlEditor.Cut();
        CopyItem.Click += (_, _) => SelectedTabView?.SqlEditor.Copy();
        PasteItem.Click += (_, _) =>
        {
            if (SelectedTabView is { } view)
            {
                _ = view.SqlEditor.PasteAsync();
            }
        };
        SelectAllItem.Click += (_, _) => SelectedTabView?.SqlEditor.SelectAllText();
        FormatSqlItem.Click += (_, _) => SelectedTabView?.SqlEditor.FormatSql();

        SystemThemeItem.Click += (_, _) => SetTheme(AppTheme.System);
        LightThemeItem.Click += (_, _) => SetTheme(AppTheme.Light);
        DarkThemeItem.Click += (_, _) => SetTheme(AppTheme.Dark);
        SchemaTreeItem.Click += (_, _) => ShowTree(SchemaTreeItem.IsChecked);
        HistoryItem.Click += (_, _) => FlyoutBase.ShowAttachedFlyout(MainMenu);
        AgentActivityItem.Click += (_, _) => ShowAgentActivity();

        NewQueryItem.Click += (_, _) => _ = ViewModel.NewTabAsync();
        ManualCommitItem.Click += async (_, _) =>
        {
            if (ViewModel.SelectedTab is { } tab)
            {
                // The item changes its state on the click. If the user cancels the question, it goes back.
                await tab.SetManualCommitAsync(ManualCommitItem.IsChecked);
                ManualCommitItem.IsChecked = tab.IsManualCommit;
            }
        };
        CloseTabItem.Click += (_, _) =>
        {
            if (ViewModel.SelectedTab is { } tab)
            {
                _ = ViewModel.CloseTabAsync(tab);
            }
        };
    }

    /// <summary>
    /// Connects the Query menu and the Color menu to the selected tab and its database.
    /// </summary>
    private void ShowTabMenu()
    {
        if (_menuTab is not null)
        {
            _menuTab.PropertyChanged -= OnMenuTabPropertyChanged;
            _menuTab.Database.PropertyChanged -= OnMenuTabPropertyChanged;
        }

        QueryTabViewModel? tab = ViewModel.SelectedTab;
        _menuTab = tab;
        if (tab is not null)
        {
            tab.PropertyChanged += OnMenuTabPropertyChanged;
            tab.Database.PropertyChanged += OnMenuTabPropertyChanged;
        }

        RunItem.Command = tab?.RunCommand ?? NoTabCommand;
        CancelItem.Command = tab?.RunCommand.CancelCommand ?? NoTabCommand;
        CommitItem.Command = tab?.CommitCommand ?? NoTabCommand;
        RollbackItem.Command = tab?.RollbackCommand ?? NoTabCommand;
        ExportDataItem.Command = tab?.ExportDataCommand ?? NoTabCommand;
        foreach (MenuFlyoutItemBase item in (MenuFlyoutItemBase[])[CloseDatabaseItem, ColorMenu, ExposeItem, ManualCommitItem, CloseTabItem, UndoItem, RedoItem, CutItem, CopyItem, PasteItem, SelectAllItem, FormatSqlItem])
        {
            item.IsEnabled = tab is not null;
        }

        UpdateTabMenuState();
    }

    private void OnMenuTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        UpdateTabMenuState();
    }

    private void UpdateTabMenuState()
    {
        ManualCommitItem.IsChecked = _menuTab?.IsManualCommit == true;
        ExposeItem.IsChecked = _menuTab?.Database.IsExposed == true;
        foreach (RadioMenuFlyoutItem item in ColorMenu.Items.OfType<RadioMenuFlyoutItem>())
        {
            item.IsChecked = _menuTab is not null && (ConnectionColor)item.Tag == _menuTab.Database.Color;
        }
    }

    private void ShowRecent()
    {
        // A MenuFlyoutSubItem has no ItemsSource, so the items are made again when the list changes.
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
            RecentMenu.Items.Add(new MenuFlyoutItem { Text = "No recent connections", IsEnabled = false });
        }
    }

    private void ShowTree(bool isVisible)
    {
        TreeCard.Visibility = isVisible ? Visibility.Visible : Visibility.Collapsed;
        TreeGrip.Visibility = TreeCard.Visibility;
        TreeColumn.Width = isVisible ? new GridLength(ClampTreeWidth(_settings.TreeWidth)) : new GridLength(0);
    }

    private void SetTheme(AppTheme theme)
    {
        ApplyTheme(theme);
        SaveSettings(_settings with { Theme = theme });
    }

    private static ElementTheme ToElementTheme(AppTheme theme)
    {
        return theme switch
        {
            AppTheme.Light => ElementTheme.Light,
            AppTheme.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
    }

    // The minimize, maximize and close buttons are drawn by Windows, so they need the theme too.
    private static TitleBarTheme ToTitleBarTheme(AppTheme theme)
    {
        return theme switch
        {
            AppTheme.Light => TitleBarTheme.Light,
            AppTheme.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
    }

    /// <summary>
    /// Opens the Agent Activity window, or brings it to the front if it is open.
    /// </summary>
    private void ShowAgentActivity()
    {
        if (_activityWindow is null)
        {
            _activityWindow = new AgentActivityWindow(new AuditLog(_paths, isReadOnly: true));
            _activityWindow.SetTheme(ToElementTheme(_settings.Theme), ToTitleBarTheme(_settings.Theme));
            _activityWindow.OpenSqlRequested += (_, entry) =>
            {
                _ = ViewModel.OpenAgentCallAsync(entry);
                Activate();
            };
            _activityWindow.Closed += (_, _) => _activityWindow = null;
        }

        _activityWindow.Activate();
    }

    private void ApplyTheme(AppTheme theme)
    {
        ((FrameworkElement)Content).RequestedTheme = ToElementTheme(theme);
        AppWindow.TitleBar.PreferredTheme = ToTitleBarTheme(theme);
        _activityWindow?.SetTheme(ToElementTheme(theme), ToTitleBarTheme(theme));

        SystemThemeItem.IsChecked = theme == AppTheme.System;
        LightThemeItem.IsChecked = theme == AppTheme.Light;
        DarkThemeItem.IsChecked = theme == AppTheme.Dark;
    }

    private async Task LoadSettingsAsync()
    {
        try
        {
            _settings = await _settingsStore.GetAsync(CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The app starts with the default settings.
        }

        TreeColumn.Width = new GridLength(ClampTreeWidth(_settings.TreeWidth));
        ApplyTheme(_settings.Theme);
    }

    private async void SaveSettings(AppSettings settings)
    {
        _settings = settings;
        try
        {
            await _settingsStore.SaveAsync(settings, CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next change saves the settings again. They are not important enough for an error.
        }
    }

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

    private async Task<TransactionChoice> AskToEndTransactionAsync(string tabHeader)
    {
        ContentDialog dialog = new()
        {
            XamlRoot = Content.XamlRoot,
            // A dialog is not part of the window content, so it does not get the theme of the window by itself.
            RequestedTheme = ((FrameworkElement)Content).ActualTheme,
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

    private async Task<SqlServerLogin?> AskForSqlServerAsync()
    {
        TextBox server = new() { Header = "Server", PlaceholderText = "localhost or host,port" };
        TextBox database = new() { Header = "Database", PlaceholderText = "Empty for the default database of the login" };
        TextBox login = new() { Header = "Login" };
        PasswordBox password = new() { Header = "Password" };
        CheckBox trust = new() { Content = "Trust the server certificate" };
        ToolTipService.SetToolTip(trust, "Accept a certificate that Windows does not trust, for example the self-signed certificate of a local container.");
        ContentDialog dialog = new()
        {
            XamlRoot = Content.XamlRoot,
            RequestedTheme = ((FrameworkElement)Content).ActualTheme,
            Title = "Connect to SQL Server",
            Content = new StackPanel { Spacing = 12, MinWidth = 360, Children = { server, database, login, password, trust } },
            PrimaryButtonText = "Connect",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };

        // The password is saved in the Windows Credential Manager, never in connections.json.
        void Validate()
        {
            dialog.IsPrimaryButtonEnabled = server.Text.Trim().Length > 0 && login.Text.Trim().Length > 0 && password.Password.Length > 0;
        }

        server.TextChanged += (_, _) => Validate();
        login.TextChanged += (_, _) => Validate();
        password.PasswordChanged += (_, _) => Validate();

        return await dialog.ShowAsync() == ContentDialogResult.Primary
            ? new SqlServerLogin(server.Text.Trim(), database.Text.Trim(), login.Text.Trim(), password.Password, trust.IsChecked == true)
            : null;
    }

    private async Task<AgentLogin?> AskForAgentLoginAsync(string databaseName)
    {
        TextBlock explanation = new()
        {
            Text = "SQL Server has no read-only connection, so agents connect with a separate login that can only read. "
                + "Glance checks its permissions on the server and refuses a login that can change data.",
            TextWrapping = TextWrapping.Wrap,
        };
        TextBox login = new() { Header = "Agent login", PlaceholderText = "For example a member of db_datareader" };
        PasswordBox password = new() { Header = "Password" };
        ContentDialog dialog = new()
        {
            XamlRoot = Content.XamlRoot,
            RequestedTheme = ((FrameworkElement)Content).ActualTheme,
            Title = $"Expose {databaseName} to agents",
            Content = new StackPanel { Spacing = 12, MaxWidth = 420, Children = { explanation, login, password } },
            PrimaryButtonText = "Expose",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };

        void Validate()
        {
            dialog.IsPrimaryButtonEnabled = login.Text.Trim().Length > 0 && password.Password.Length > 0;
        }

        login.TextChanged += (_, _) => Validate();
        password.PasswordChanged += (_, _) => Validate();

        return await dialog.ShowAsync() == ContentDialogResult.Primary
            ? new AgentLogin(login.Text.Trim(), password.Password)
            : null;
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
            ShowTabMenu();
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
        ToggleMenuFlyoutItem expose = new() { Text = "Expose to agents", IsChecked = database.IsExposed };
        expose.Click += (_, _) => _ = ViewModel.SetExposedAsync(database, expose.IsChecked);
        menu.Items.Add(expose);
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
}