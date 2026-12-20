using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data.Common;
using System.Globalization;

using Glance.Core.Agents;
using Glance.Core.Export;
using Glance.Core.History;
using Glance.Core.Mvvm;
using Glance.Core.Providers;
using Glance.Core.Settings;
using Glance.Providers.SqlServer;

namespace Glance.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    /// <summary>
    /// The provider of database files, which <see cref="OpenCommand"/> opens.
    /// </summary>
    public const string FileProviderId = "sqlite";

    private readonly IReadOnlyList<IDatabaseProvider> _providers;
    private readonly ConnectionStore _connectionStore;
    private readonly ICredentialStore _credentials;
    private readonly QueryHistory _history;
    private readonly Func<Task<string?>> _pickDatabaseFile;
    private readonly Func<Task<SqlServerLogin?>> _askForSqlServer;
    private readonly Func<string, Task<AgentLogin?>> _askForAgentLogin;
    private readonly Func<string, IReadOnlyList<FileTypeChoice>, Task<string?>> _pickSaveFile;
    private readonly Func<string, Task<TransactionChoice>> _askToEndTransaction;
    private readonly List<DatabaseViewModel> _databases = [];
    private IReadOnlyList<HistoryEntry> _historyEntries = [];
    private ConnectionProfile? _profileToOpen;
    private int _lastQueryNumber;

    /// <param name="providers">The providers. A profile uses the provider whose <see cref="IDatabaseProvider.Id"/> it names.</param>
    /// <param name="connectionStore">Keeps the recent connections.</param>
    /// <param name="credentials">Keeps the passwords of the connections.</param>
    /// <param name="history">Keeps the runs of all tabs.</param>
    /// <param name="pickDatabaseFile">Asks the user for a file. Returns <see langword="null"/> if the user cancels.</param>
    /// <param name="askForSqlServer">Asks the user for a SQL Server and a login. Returns <see langword="null"/> if the user cancels.</param>
    /// <param name="askForAgentLogin">
    /// Asks the user for the read-only login that agents use for a SQL Server database. Gets the name of the database.
    /// Returns <see langword="null"/> if the user cancels.
    /// </param>
    /// <param name="pickSaveFile">
    /// Asks the user where to save a file. Gets a suggested file name without an extension, and the file types.
    /// Returns <see langword="null"/> if the user cancels.
    /// </param>
    /// <param name="askToEndTransaction">
    /// Asks the user to commit or roll back the open transaction of a tab. Gets the tab header.
    /// </param>
    public MainViewModel(
        IReadOnlyList<IDatabaseProvider> providers,
        ConnectionStore connectionStore,
        ICredentialStore credentials,
        QueryHistory history,
        Func<Task<string?>> pickDatabaseFile,
        Func<Task<SqlServerLogin?>> askForSqlServer,
        Func<string, Task<AgentLogin?>> askForAgentLogin,
        Func<string, IReadOnlyList<FileTypeChoice>, Task<string?>> pickSaveFile,
        Func<string, Task<TransactionChoice>> askToEndTransaction)
    {
        ArgumentNullException.ThrowIfNull(providers);
        ArgumentNullException.ThrowIfNull(connectionStore);
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(pickDatabaseFile);
        ArgumentNullException.ThrowIfNull(askForSqlServer);
        ArgumentNullException.ThrowIfNull(askForAgentLogin);
        ArgumentNullException.ThrowIfNull(pickSaveFile);
        ArgumentNullException.ThrowIfNull(askToEndTransaction);
        _providers = providers;
        _connectionStore = connectionStore;
        _credentials = credentials;
        _history = history;
        _pickDatabaseFile = pickDatabaseFile;
        _askForSqlServer = askForSqlServer;
        _askForAgentLogin = askForAgentLogin;
        _pickSaveFile = pickSaveFile;
        _askToEndTransaction = askToEndTransaction;
        OpenCommand = new AsyncRelayCommand(OpenAsync);
        ConnectSqlServerCommand = new AsyncRelayCommand(ConnectSqlServerAsync);
        ExportSchemaCommand = new AsyncRelayCommand(_ => ExportSchemaAsync(SelectedTab?.Database), () => SelectedTab is not null);
    }

    /// <summary>
    /// Asks the user for a database file and opens it beside the open databases.
    /// </summary>
    public AsyncRelayCommand OpenCommand { get; }

    /// <summary>
    /// Asks the user for a SQL Server and a SQL login, and opens the database beside the open databases.
    /// </summary>
    public AsyncRelayCommand ConnectSqlServerCommand { get; }

    /// <summary>
    /// The recently opened databases, newest first.
    /// </summary>
    public ObservableCollection<ConnectionProfile> RecentConnections { get; } = [];

    /// <summary>
    /// Saves the schema of the database of the selected tab as SQL, Markdown or JSON. The file extension that the user
    /// picks selects the format.
    /// </summary>
    public AsyncRelayCommand ExportSchemaCommand { get; }

    /// <summary>
    /// The root nodes of the schema tree: 1 for each open database.
    /// </summary>
    public ObservableCollection<SchemaNodeViewModel> SchemaNodes { get; } = [];

    /// <summary>
    /// The query tabs of all open databases.
    /// </summary>
    public ObservableCollection<QueryTabViewModel> Tabs { get; } = [];

    public QueryTabViewModel? SelectedTab
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                ExportSchemaCommand.NotifyCanExecuteChanged();
            }
        }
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
    /// The text to find in the names of the tables and views of all databases. The compare ignores case.
    /// </summary>
    public string TreeSearch
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                foreach (DatabaseViewModel database in _databases)
                {
                    database.Filter = value;
                }
            }
        }
    } = "";

    /// <summary>
    /// <see langword="true"/> while at least 1 database is open. The tabs show only then.
    /// </summary>
    public bool IsDatabaseOpen => _databases.Count > 0;

    /// <summary>
    /// <see langword="true"/> if a tab has a transaction that is not committed.
    /// </summary>
    public bool HasOpenTransaction => Tabs.Any(t => t.IsTransactionOpen);

    public string Status
    {
        get;
        private set => SetProperty(ref field, value);
    } = "Open a SQLite database file or connect to a SQL Server.";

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
    /// Opens a new, empty query tab for the database of the selected tab, or else for the last open database.
    /// </summary>
    public async Task NewTabAsync()
    {
        if ((SelectedTab?.Database ?? _databases.LastOrDefault()) is { } database)
        {
            await NewTabAsync(database);
        }
    }

    /// <summary>
    /// Opens a new, empty query tab for a database and selects it.
    /// </summary>
    public async Task NewTabAsync(DatabaseViewModel database)
    {
        await AddTabAsync(database, "");
    }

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
    /// Closes the tabs of a database, then the database.
    /// </summary>
    /// <returns><see langword="false"/> if the user keeps a tab open, so the database stays open.</returns>
    public async Task<bool> CloseDatabaseAsync(DatabaseViewModel database)
    {
        ArgumentNullException.ThrowIfNull(database);
        foreach (QueryTabViewModel tab in Tabs.Where(t => t.Database == database).ToList())
        {
            if (!await CloseTabAsync(tab))
            {
                return false;
            }
        }

        _databases.Remove(database);
        SchemaNodes.Remove(database.Node);
        await database.DisposeAsync();
        OnPropertyChanged(nameof(IsDatabaseOpen));
        Status = $"Closed {database.Profile.Name}.";
        return true;
    }

    /// <summary>
    /// Closes all databases. Call it before the window closes.
    /// </summary>
    /// <returns><see langword="false"/> if the user keeps a tab open.</returns>
    public async Task<bool> CloseAllAsync()
    {
        foreach (DatabaseViewModel database in _databases.ToList())
        {
            if (!await CloseDatabaseAsync(database))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Opens a table or view of a tree node in a new tab with the name of the object.
    /// </summary>
    public async Task OpenTableAsync(SchemaNodeViewModel node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.SchemaObject is not { } schemaObject || FindDatabase(node) is not { } database)
        {
            return;
        }

        if (await AddTabAsync(database, "", schemaObject.Schema is { } schema ? $"{schema}.{schemaObject.Name}" : schemaObject.Name) is { } tab)
        {
            await tab.OpenTableAsync(schemaObject);
        }
    }

    /// <summary>
    /// Opens the SQL of an agent call in a new tab of its database. Opens the database first if it is not open.
    /// </summary>
    /// <remarks>
    /// The log keeps the name that the agent used, so the database is found among the exposed connections by that name.
    /// </remarks>
    public async Task OpenAgentCallAsync(AuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        IReadOnlyList<ConnectionProfile> exposed;
        try
        {
            exposed = await _connectionStore.GetExposedAsync(CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = $"Cannot read the exposed connections: {exception.Message}";
            return;
        }

        if (AgentGateway.NameConnections(exposed).FirstOrDefault(c => c.Name == entry.Start.ConnectionName).Profile is not { } profile)
        {
            Status = $"'{entry.Start.ConnectionName}' is not exposed to agents now, so Glance cannot find its database.";
            return;
        }

        if (await GetOrOpenDatabaseAsync(profile, CancellationToken.None) is { } database)
        {
            await AddTabAsync(database, entry.Start.SqlText ?? "");
        }
    }

    /// <summary>
    /// Opens the SQL of a history entry in a new tab of its database. Opens the database first if it is not open.
    /// </summary>
    public async Task OpenFromHistoryAsync(HistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ConnectionProfile profile = new(entry.ConnectionName ?? Path.GetFileName(entry.DataSource), entry.ProviderId ?? FileProviderId, entry.DataSource);
        if (await GetOrOpenDatabaseAsync(profile, CancellationToken.None) is { } database)
        {
            await AddTabAsync(database, entry.Sql);
        }
    }

    /// <summary>
    /// Saves the schema of a database as SQL, Markdown or JSON. The file extension that the user picks selects the format.
    /// </summary>
    public async Task ExportSchemaAsync(DatabaseViewModel? database)
    {
        if (database is null)
        {
            return;
        }

        string name = database.Profile.Name;
        string? path = await _pickSaveFile(
            $"{Path.GetFileNameWithoutExtension(name)}-schema",
            [new("SQL script", ".sql"), new("Markdown", ".md"), new("JSON", ".json")]);
        if (path is null)
        {
            return;
        }

        try
        {
            IReadOnlyList<ExportedObject> objects = await SchemaExport.ReadAsync(database.Provider, database.Connection, CancellationToken.None);
            string text = Path.GetExtension(path).ToUpperInvariant() switch
            {
                ".MD" => SchemaExport.ToMarkdown(name, objects),
                ".JSON" => SchemaExport.ToJson(name, objects),
                _ => SchemaExport.ToSql(name, objects),
            };
            await File.WriteAllTextAsync(path, text, CancellationToken.None);
            Status = $"Exported {objects.Count} tables and views of {name} to {path}";
        }
        catch (Exception exception) when (exception is DbException or IOException or UnauthorizedAccessException)
        {
            Status = $"Error: {exception.Message}";
        }
    }

    /// <summary>
    /// Sets the color of a database and saves it. A failure to save does not stop the user, so it only shows in the status line.
    /// </summary>
    public async Task SetColorAsync(DatabaseViewModel database, ConnectionColor color)
    {
        ArgumentNullException.ThrowIfNull(database);
        database.Color = color;
        try
        {
            await _connectionStore.SetColorAsync(database.Profile, color, CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = $"Cannot save the color: {exception.Message}";
        }
    }

    /// <summary>
    /// Lets agents read a database through <c>glance-mcp.exe</c>, or stops it. The connection is read-only for agents.
    /// </summary>
    /// <remarks>
    /// A database without a read-only connection mode, for example SQL Server, needs a read-only login for agents. The
    /// user gives it when the database is exposed, and Glance refuses a login that can change data. When agents stop,
    /// the login is deleted.
    /// </remarks>
    public async Task SetExposedAsync(DatabaseViewModel database, bool isExposed)
    {
        ArgumentNullException.ThrowIfNull(database);
        bool needsAgentLogin = database.Profile.ProviderId != FileProviderId;
        if (isExposed && needsAgentLogin && !await SaveAgentLoginAsync(database))
        {
            database.IsExposed = false;
            return;
        }

        try
        {
            await _connectionStore.SetExposedAsync(database.Profile, isExposed, CancellationToken.None);
            database.IsExposed = isExposed;
            Status = isExposed ? $"Agents can read {database.Profile.Name} now." : $"Agents cannot read {database.Profile.Name} now.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = $"Cannot save the agent access: {exception.Message}";
            return;
        }

        if (!isExposed && needsAgentLogin)
        {
            try
            {
                _credentials.DeleteAgentLogin(database.Profile);
            }
            catch (Win32Exception exception)
            {
                Status += $" Cannot delete the agent login: {exception.Message}";
            }
        }
    }

    /// <summary>
    /// Asks for the agent login, saves it and checks on the server that it can only read. Returns <see langword="false"/>
    /// if the user cancels or the login cannot be used. A login that cannot be used is not kept.
    /// </summary>
    private async Task<bool> SaveAgentLoginAsync(DatabaseViewModel database)
    {
        ConnectionProfile profile = database.Profile;
        if (await _askForAgentLogin(profile.Name) is not { } login)
        {
            Status = $"Agents cannot read {profile.Name}.";
            return false;
        }

        try
        {
            _credentials.SaveAgentLogin(profile, login);
        }
        catch (Win32Exception exception)
        {
            Status = $"Cannot save the agent login: {exception.Message}";
            return false;
        }

        Status = $"Checking the permissions of {login.Login}…";
        try
        {
            await using DbConnection connection = database.Provider.CreateConnection(profile, isReadOnly: true);
            await connection.OpenAsync(CancellationToken.None);
            await database.Provider.VerifyReadOnlyAsync(connection, CancellationToken.None);
            return true;
        }
        catch (Exception exception) when (exception is DbException or ReadOnlyAccessException)
        {
            Status = $"Agents cannot read {profile.Name}: {exception.Message}";
        }

        try
        {
            _credentials.DeleteAgentLogin(profile);
        }
        catch (Win32Exception exception)
        {
            Status += $" Cannot delete the agent login: {exception.Message}";
        }

        return false;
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

    /// <summary>
    /// Finds the database of a tree node: the root node of the database, or a table or view of it.
    /// </summary>
    private DatabaseViewModel? FindDatabase(SchemaNodeViewModel node)
    {
        return node.Database ?? _databases.FirstOrDefault(d => d.Contains(node));
    }

    /// <param name="database">The database of the tab.</param>
    /// <param name="sql">The first text of the editor.</param>
    /// <param name="name">The name of the tab, or <see langword="null"/> for the next "Query N".</param>
    /// <returns>The new tab, or <see langword="null"/> if the connection fails.</returns>
    private async Task<QueryTabViewModel?> AddTabAsync(DatabaseViewModel database, string sql, string? name = null)
    {
        DbConnection connection = database.Provider.CreateConnection(database.Profile, isReadOnly: false);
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

        if (name is null)
        {
            _lastQueryNumber++;
            name = string.Create(CultureInfo.CurrentCulture, $"Query {_lastQueryNumber}");
        }

        QueryTabViewModel tab = new(name, sql, database, database.Provider, connection, _history, _pickSaveFile, _askToEndTransaction);
        tab.SchemaChanged += OnSchemaChanged;
        Tabs.Add(tab);
        SelectedTab = tab;
        return tab;
    }

    private async void OnSchemaChanged(object? sender, EventArgs e)
    {
        if (sender is not QueryTabViewModel { Database: var database })
        {
            return;
        }

        try
        {
            await database.LoadSchemaAsync(CancellationToken.None);
        }
        catch (DbException exception)
        {
            Status = $"Cannot read the schema of {database.Profile.Name}: {exception.Message}";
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

            profile = new ConnectionProfile(Path.GetFileName(path), FileProviderId, path);
        }

        if (_databases.FirstOrDefault(d => d.IsSame(profile)) is { } open)
        {
            // An open database does not open a second time. Its last tab is selected, or a new one opens.
            if (Tabs.LastOrDefault(t => t.Database == open) is { } tab)
            {
                SelectedTab = tab;
            }
            else
            {
                await NewTabAsync(open);
            }

            Status = $"{open.Profile.Name} is already open.";
            return;
        }

        if (await GetOrOpenDatabaseAsync(profile, cancellationToken) is { } database)
        {
            await NewTabAsync(database);
        }
    }

    private async Task ConnectSqlServerAsync(CancellationToken cancellationToken)
    {
        if (await _askForSqlServer() is not { } login)
        {
            return;
        }

        ConnectionProfile profile = SqlServerProvider.CreateProfile(login.Server, login.Database, login.Login, login.TrustServerCertificate);
        try
        {
            // The provider reads the password from the store when it connects, so the password is saved first.
            _credentials.SavePassword(profile, login.Password);
        }
        catch (Win32Exception exception)
        {
            Status = $"Cannot save the password in the Windows Credential Manager: {exception.Message}";
            return;
        }

        if (await GetOrOpenDatabaseAsync(profile, cancellationToken) is { } database)
        {
            await NewTabAsync(database);
        }
        else
        {
            try
            {
                // A password that did not work is not kept.
                _credentials.DeletePassword(profile);
            }
            catch (Win32Exception)
            {
                // The status line already shows why the connection failed. A password that stays does no harm.
            }
        }
    }

    /// <returns>The database, or <see langword="null"/> if it cannot open.</returns>
    private async Task<DatabaseViewModel?> GetOrOpenDatabaseAsync(ConnectionProfile profile, CancellationToken cancellationToken)
    {
        if (_databases.FirstOrDefault(d => d.IsSame(profile)) is { } open)
        {
            return open;
        }

        if (_providers.FirstOrDefault(p => p.Id == profile.ProviderId) is not { } provider)
        {
            Status = $"Cannot open {profile.Name}: Glance has no provider for '{profile.ProviderId}'.";
            return null;
        }

        DatabaseViewModel database;
        try
        {
            Status = $"Opening {profile.Name}…";
            database = await DatabaseViewModel.OpenAsync(provider, profile, cancellationToken);
        }
        catch (DbException exception)
        {
            Status = $"Cannot open {profile.Name}: {exception.Message}";
            return null;
        }

        database.Color = await GetColorAsync(profile);
        database.IsExposed = await IsExposedAsync(profile);
        database.Filter = TreeSearch;
        _databases.Add(database);
        SchemaNodes.Add(database.Node);
        OnPropertyChanged(nameof(IsDatabaseOpen));
        Status = $"{profile.Name}: {database.ObjectCount} tables and views";
        await AddRecentAsync(profile);
        return database;
    }

    private async Task<bool> IsExposedAsync(ConnectionProfile profile)
    {
        try
        {
            return await _connectionStore.IsExposedAsync(profile, CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = $"Cannot read the agent access of {profile.Name}: {exception.Message}";
            return false;
        }
    }

    private async Task<ConnectionColor> GetColorAsync(ConnectionProfile profile)
    {
        try
        {
            return await _connectionStore.GetColorAsync(profile, CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status = $"Cannot read the color of {profile.Name}: {exception.Message}";
            return ConnectionColor.None;
        }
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
}