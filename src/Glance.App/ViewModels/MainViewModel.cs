using System.Collections.ObjectModel;
using System.Data.Common;
using System.Globalization;

using Glance.Core.Export;
using Glance.Core.History;
using Glance.Core.Mvvm;
using Glance.Core.Providers;
using Glance.Core.Schema;
using Glance.Core.Settings;

namespace Glance.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly IDatabaseProvider _provider;
    private readonly ConnectionStore _connectionStore;
    private readonly QueryHistory _history;
    private readonly Func<Task<string?>> _pickDatabaseFile;
    private readonly Func<string, IReadOnlyList<FileTypeChoice>, Task<string?>> _pickSaveFile;
    private readonly Func<string, Task<TransactionChoice>> _askToEndTransaction;
    private IReadOnlyList<HistoryEntry> _historyEntries = [];

    // This connection reads the schema. Each tab has its own connection for its runs.
    private DbConnection? _connection;
    private ConnectionProfile? _profile;
    private ConnectionProfile? _profileToOpen;
    private int _lastQueryNumber;

    /// <param name="provider">The provider that opens the database file.</param>
    /// <param name="connectionStore">Keeps the recent connections.</param>
    /// <param name="history">Keeps the runs of all tabs.</param>
    /// <param name="pickDatabaseFile">Asks the user for a file. Returns <see langword="null"/> if the user cancels.</param>
    /// <param name="pickSaveFile">
    /// Asks the user where to save a file. Gets a suggested file name without an extension, and the file types.
    /// Returns <see langword="null"/> if the user cancels.
    /// </param>
    /// <param name="askToEndTransaction">
    /// Asks the user to commit or roll back the open transaction of a tab. Gets the tab header.
    /// </param>
    public MainViewModel(
        IDatabaseProvider provider,
        ConnectionStore connectionStore,
        QueryHistory history,
        Func<Task<string?>> pickDatabaseFile,
        Func<string, IReadOnlyList<FileTypeChoice>, Task<string?>> pickSaveFile,
        Func<string, Task<TransactionChoice>> askToEndTransaction)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(connectionStore);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(pickDatabaseFile);
        ArgumentNullException.ThrowIfNull(pickSaveFile);
        ArgumentNullException.ThrowIfNull(askToEndTransaction);
        _provider = provider;
        _connectionStore = connectionStore;
        _history = history;
        _pickDatabaseFile = pickDatabaseFile;
        _pickSaveFile = pickSaveFile;
        _askToEndTransaction = askToEndTransaction;
        OpenCommand = new AsyncRelayCommand(OpenAsync);
        ExportSchemaCommand = new AsyncRelayCommand(ExportSchemaAsync, () => _connection is not null);
    }

    /// <summary>
    /// Asks the user for a database file and opens it.
    /// </summary>
    public AsyncRelayCommand OpenCommand { get; }

    /// <summary>
    /// The recently opened databases, newest first.
    /// </summary>
    public ObservableCollection<ConnectionProfile> RecentConnections { get; } = [];

    /// <summary>
    /// Saves the schema as SQL, Markdown or JSON. The file extension that the user picks selects the format.
    /// </summary>
    public AsyncRelayCommand ExportSchemaCommand { get; }

    /// <summary>
    /// The root nodes of the schema tree of the open database.
    /// </summary>
    public ObservableCollection<SchemaNodeViewModel> SchemaNodes { get; } = [];

    /// <summary>
    /// The query tabs of the open database.
    /// </summary>
    public ObservableCollection<QueryTabViewModel> Tabs { get; } = [];

    public QueryTabViewModel? SelectedTab
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>
    /// The history entries that contain <see cref="HistorySearch"/>, newest first.
    /// </summary>
    public ObservableCollection<HistoryItem> HistoryItems { get; } = [];

    /// <summary>
    /// The text to find in the history. The compare ignores case.
    /// </summary>
    public string HistorySearch
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                ShowHistory();
            }
        }
    } = "";

    /// <summary>
    /// <see langword="true"/> while a database is open. The tabs show only then.
    /// </summary>
    public bool IsDatabaseOpen => _connection is not null;

    public string Status
    {
        get;
        private set => SetProperty(ref field, value);
    } = "Open a SQLite database file.";

    /// <summary>
    /// Reads the recent connections. Call it 1 time at startup.
    /// </summary>
    public async Task LoadRecentAsync()
    {
        try
        {
            ShowRecent(await _connectionStore.GetRecentAsync(CancellationToken.None));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = $"Cannot read the recent connections: {exception.Message}";
        }
    }

    /// <summary>
    /// Opens a recent connection. Does nothing while a database opens.
    /// </summary>
    public async Task OpenRecentAsync(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!OpenCommand.CanExecute(null))
        {
            return;
        }

        // OpenAsync uses this profile 1 time, in place of the file picker.
        _profileToOpen = profile;
        await OpenCommand.ExecuteAsync();
    }

    /// <summary>
    /// Opens a new, empty query tab and selects it.
    /// </summary>
    public async Task NewTabAsync()
    {
        await AddTabAsync(NextQueryName(), "");
    }

    /// <summary>
    /// <see langword="true"/> if a tab has a transaction that is not committed.
    /// </summary>
    public bool HasOpenTransaction => Tabs.Any(t => t.IsTransactionOpen);

    /// <summary>
    /// Closes a tab and its connection. If the tab has an open transaction, the user must commit or roll back first.
    /// </summary>
    /// <returns><see langword="false"/> if the tab stays open.</returns>
    public async Task<bool> CloseTabAsync(QueryTabViewModel tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        int index = Tabs.IndexOf(tab);
        if (index < 0)
        {
            return true;
        }

        if (!await tab.TryEndTransactionAsync())
        {
            SelectedTab = tab;
            return false;
        }

        Tabs.RemoveAt(index);
        if (SelectedTab == tab)
        {
            SelectedTab = Tabs.Count > 0 ? Tabs[Math.Min(index, Tabs.Count - 1)] : null;
        }

        tab.SchemaChanged -= OnSchemaChanged;
        await tab.DisposeAsync();
        return true;
    }

    /// <summary>
    /// Opens a table or view in a new tab with the name of the object.
    /// </summary>
    public async Task OpenTableAsync(SchemaObject schemaObject)
    {
        ArgumentNullException.ThrowIfNull(schemaObject);
        if (await AddTabAsync(schemaObject.Name, "") is { } tab)
        {
            await tab.OpenTableAsync(schemaObject);
        }
    }

    /// <summary>
    /// Opens the SQL of a history entry in a new tab.
    /// </summary>
    public async Task OpenFromHistoryAsync(HistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        await AddTabAsync(NextQueryName(), entry.Sql);
    }

    /// <summary>
    /// Reads the history for the history list.
    /// </summary>
    public async Task LoadHistoryAsync()
    {
        try
        {
            _historyEntries = await _history.GetAllAsync(CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = $"Cannot read the history: {exception.Message}";
        }

        ShowHistory();
    }

    private void ShowHistory()
    {
        HistoryItems.Clear();
        foreach (HistoryEntry entry in _historyEntries)
        {
            if (entry.Sql.Contains(HistorySearch, StringComparison.CurrentCultureIgnoreCase))
            {
                HistoryItems.Add(new HistoryItem(entry));
            }
        }
    }

    private string NextQueryName()
    {
        _lastQueryNumber++;
        return string.Create(CultureInfo.CurrentCulture, $"Query {_lastQueryNumber}");
    }

    /// <returns>The new tab, or <see langword="null"/> if no database is open or the connection fails.</returns>
    private async Task<QueryTabViewModel?> AddTabAsync(string header, string sql)
    {
        if (_profile is null)
        {
            return null;
        }

        // The user has full read and write access. Only agents get read-only connections.
        DbConnection connection = _provider.CreateConnection(_profile, isReadOnly: false);
        try
        {
            await connection.OpenAsync();
        }
        catch (DbException exception)
        {
            await connection.DisposeAsync();
            Status = $"Cannot open a new tab: {exception.Message}";
            return null;
        }

        QueryTabViewModel tab = new(header, sql, _provider, connection, _profile.DataSource, _history, _pickSaveFile, _askToEndTransaction);
        tab.SchemaChanged += OnSchemaChanged;
        Tabs.Add(tab);
        SelectedTab = tab;
        return tab;
    }

    private async void OnSchemaChanged(object? sender, EventArgs e)
    {
        if (_connection is null)
        {
            return;
        }

        try
        {
            await LoadSchemaAsync(_connection, CancellationToken.None);
        }
        catch (DbException exception)
        {
            Status = $"Cannot read the schema: {exception.Message}";
        }
    }

    private async Task OpenAsync(CancellationToken cancellationToken)
    {
        ConnectionProfile? profile = _profileToOpen;
        _profileToOpen = null;
        if (profile is null)
        {
            string? path = await _pickDatabaseFile();
            if (path is null)
            {
                return;
            }

            profile = new ConnectionProfile(Path.GetFileName(path), _provider.Id, path);
        }

        if (!await CloseAsync())
        {
            return;
        }

        DbConnection connection = _provider.CreateConnection(profile, isReadOnly: false);
        int objectCount;
        try
        {
            await connection.OpenAsync(cancellationToken);
            objectCount = await LoadSchemaAsync(connection, cancellationToken);
        }
        catch (DbException exception)
        {
            await connection.DisposeAsync();
            Status = $"Cannot open {profile.Name}: {exception.Message}";
            return;
        }

        _connection = connection;
        _profile = profile;
        ExportSchemaCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsDatabaseOpen));
        Status = $"{profile.Name}: {objectCount} tables and views";
        await AddTabAsync(NextQueryName(), "");
        await AddRecentAsync(profile);
    }

    /// <summary>
    /// Puts the open database first in the recent list. A failure here does not stop the user, so it only shows in the status line.
    /// </summary>
    private async Task AddRecentAsync(ConnectionProfile profile)
    {
        try
        {
            ShowRecent(await _connectionStore.AddRecentAsync(profile, CancellationToken.None));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status += $" · Cannot save the recent connections: {exception.Message}";
        }
    }

    private void ShowRecent(IReadOnlyList<ConnectionProfile> recent)
    {
        RecentConnections.Clear();
        foreach (ConnectionProfile profile in recent)
        {
            RecentConnections.Add(profile);
        }
    }

    private async Task ExportSchemaAsync(CancellationToken cancellationToken)
    {
        if (_connection is null || _profile is null)
        {
            return;
        }

        string? path = await _pickSaveFile(
            $"{Path.GetFileNameWithoutExtension(_profile.Name)}-schema",
            [new("SQL script", ".sql"), new("Markdown", ".md"), new("JSON", ".json")]);
        if (path is null)
        {
            return;
        }

        try
        {
            IReadOnlyList<ExportedObject> objects = await SchemaExport.ReadAsync(_provider, _connection, cancellationToken);
            string text = Path.GetExtension(path).ToUpperInvariant() switch
            {
                ".MD" => SchemaExport.ToMarkdown(_profile.Name, objects),
                ".JSON" => SchemaExport.ToJson(_profile.Name, objects),
                _ => SchemaExport.ToSql(_profile.Name, objects),
            };
            await File.WriteAllTextAsync(path, text, cancellationToken);
            Status = $"Exported {objects.Count} tables and views to {path}";
        }
        catch (Exception exception) when (exception is DbException or IOException or UnauthorizedAccessException)
        {
            Status = $"Error: {exception.Message}";
        }
    }

    /// <returns>The number of tables and views.</returns>
    private async Task<int> LoadSchemaAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        DatabaseSchema schema = await _provider.GetSchemaAsync(connection, cancellationToken);
        SchemaNodes.Clear();
        foreach (SchemaNodeViewModel node in SchemaTreeBuilder.BuildRoots(
            schema, o => _provider.GetObjectDetailsAsync(connection, o, CancellationToken.None)))
        {
            SchemaNodes.Add(node);
        }

        return schema.Objects.Count;
    }

    /// <summary>
    /// Closes all tabs and the database. Call it also before the window closes.
    /// </summary>
    /// <returns><see langword="false"/> if the user keeps a tab open, so the database stays open.</returns>
    public async Task<bool> CloseAsync()
    {
        foreach (QueryTabViewModel tab in Tabs.ToList())
        {
            if (!await CloseTabAsync(tab))
            {
                return false;
            }
        }

        _lastQueryNumber = 0;
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
            _connection = null;
            _profile = null;
            ExportSchemaCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(IsDatabaseOpen));
        }

        SchemaNodes.Clear();
        return true;
    }
}