using System.Collections.ObjectModel;
using System.Data.Common;
using System.Diagnostics;

using Glance.Core.Export;
using Glance.Core.Mvvm;
using Glance.Core.Providers;
using Glance.Core.Schema;
using Glance.Core.Settings;

namespace Glance.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly IDatabaseProvider _provider;
    private readonly ConnectionStore _connectionStore;
    private readonly Func<Task<string?>> _pickDatabaseFile;
    private readonly Func<string, IReadOnlyList<FileTypeChoice>, Task<string?>> _pickSaveFile;
    private DbConnection? _connection;
    private string _databaseName = "";
    private TimeSpan _duration;
    private SchemaObject? _tableToOpen;
    private ConnectionProfile? _profileToOpen;
    private string? _resultTableName;

    /// <param name="provider">The provider that opens the database file.</param>
    /// <param name="connectionStore">Keeps the recent connections.</param>
    /// <param name="pickDatabaseFile">Asks the user for a file. Returns <see langword="null"/> if the user cancels.</param>
    /// <param name="pickSaveFile">
    /// Asks the user where to save a file. Gets a suggested file name without an extension, and the file types.
    /// Returns <see langword="null"/> if the user cancels.
    /// </param>
    public MainViewModel(
        IDatabaseProvider provider,
        ConnectionStore connectionStore,
        Func<Task<string?>> pickDatabaseFile,
        Func<string, IReadOnlyList<FileTypeChoice>, Task<string?>> pickSaveFile)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(connectionStore);
        ArgumentNullException.ThrowIfNull(pickDatabaseFile);
        ArgumentNullException.ThrowIfNull(pickSaveFile);
        _provider = provider;
        _connectionStore = connectionStore;
        _pickDatabaseFile = pickDatabaseFile;
        _pickSaveFile = pickSaveFile;
        OpenCommand = new AsyncRelayCommand(OpenAsync);
        RunCommand = new AsyncRelayCommand(RunAsync, () => _connection is not null);
        ExportSchemaCommand = new AsyncRelayCommand(ExportSchemaAsync, () => _connection is not null);
        ExportDataCommand = new AsyncRelayCommand(ExportDataAsync, () => Run is { ResultSets.Count: > 0 });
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
    /// Runs <see cref="SelectedSql"/> if it is not empty, else <see cref="Sql"/>.
    /// </summary>
    public AsyncRelayCommand RunCommand { get; }

    /// <summary>
    /// Saves the schema as SQL, Markdown or JSON. The file extension that the user picks selects the format.
    /// </summary>
    public AsyncRelayCommand ExportSchemaCommand { get; }

    /// <summary>
    /// Saves all rows of the last result set as CSV, JSON or INSERT statements. The file extension selects the format.
    /// </summary>
    public AsyncRelayCommand ExportDataCommand { get; }

    /// <summary>
    /// The root nodes of the schema tree of the open database.
    /// </summary>
    public ObservableCollection<SchemaNodeViewModel> SchemaNodes { get; } = [];

    /// <summary>
    /// The text of the query editor.
    /// </summary>
    public string Sql
    {
        get;
        set => SetProperty(ref field, value);
    } = "";

    /// <summary>
    /// The selected text of the query editor.
    /// </summary>
    public string SelectedSql { get; set; } = "";

    /// <summary>
    /// <see langword="true"/> while a database is open. The editor and the results show only then.
    /// </summary>
    public bool IsDatabaseOpen => _connection is not null;

    /// <summary>
    /// The results of the last run, or <see langword="null"/>.
    /// </summary>
    public QueryRunViewModel? Run
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                ExportDataCommand.NotifyCanExecuteChanged();
            }
        }
    }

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

        await CloseAsync();

        // The user has full read and write access. Only agents get read-only connections.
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
        _databaseName = profile.Name;
        RunCommand.NotifyCanExecuteChanged();
        ExportSchemaCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsDatabaseOpen));
        Status = $"{_databaseName}: {objectCount} tables and views";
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

    /// <summary>
    /// Shows all rows of a table or view, page by page. The editor text does not change.
    /// Does nothing while a run is active.
    /// </summary>
    public async Task OpenTableAsync(SchemaObject schemaObject)
    {
        ArgumentNullException.ThrowIfNull(schemaObject);
        if (!RunCommand.CanExecute(null))
        {
            return;
        }

        // RunAsync uses this table 1 time. The run goes through RunCommand, so Cancel works for it too.
        _tableToOpen = schemaObject;
        await RunCommand.ExecuteAsync();
    }

    private async Task ExportSchemaAsync(CancellationToken cancellationToken)
    {
        if (_connection is null)
        {
            return;
        }

        string? path = await _pickSaveFile(
            $"{Path.GetFileNameWithoutExtension(_databaseName)}-schema",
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
                ".MD" => SchemaExport.ToMarkdown(_databaseName, objects),
                ".JSON" => SchemaExport.ToJson(_databaseName, objects),
                _ => SchemaExport.ToSql(_databaseName, objects),
            };
            await File.WriteAllTextAsync(path, text, cancellationToken);
            Status = $"Exported {objects.Count} tables and views to {path}";
        }
        catch (Exception exception) when (exception is DbException or IOException or UnauthorizedAccessException)
        {
            Status = $"Error: {exception.Message}";
        }
    }

    private async Task ExportDataAsync(CancellationToken cancellationToken)
    {
        if (Run is not { ResultSets.Count: > 0 })
        {
            return;
        }

        // The last result set is the one that pages. A table that was opened from the tree gives the name for INSERT.
        ResultSetViewModel result = Run.ResultSets[^1];
        string table = _resultTableName ?? "query_result";
        string? path = await _pickSaveFile(table, [new("CSV", ".csv"), new("JSON", ".json"), new("SQL INSERT statements", ".sql")]);
        if (path is null)
        {
            return;
        }

        try
        {
            Status = "Exporting…";
            await result.LoadAllAsync(cancellationToken);
            IEnumerable<IReadOnlyList<object?>> rows = result.Rows.Select(r => r.Values);
            await using (FileStream stream = File.Create(path))
            {
                switch (Path.GetExtension(path).ToUpperInvariant())
                {
                    case ".JSON":
                        await DataExport.WriteJsonAsync(stream, result.Columns, rows, cancellationToken);
                        break;
                    case ".SQL":
                        await DataExport.WriteInsertsAsync(stream, _provider, table, result.Columns, rows, cancellationToken);
                        break;
                    default:
                        await DataExport.WriteCsvAsync(stream, result.Columns, rows, cancellationToken);
                        break;
                }
            }

            Status = $"Exported {result.Rows.Count:N0} rows to {path}";
        }
        catch (Exception exception) when (exception is DbException or IOException or UnauthorizedAccessException)
        {
            Status = $"Error: {exception.Message}";
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        SchemaObject? table = _tableToOpen;
        _tableToOpen = null;
        string sql = table is not null
            ? $"SELECT * FROM {_provider.QuoteIdentifier(table.Name)}"
            : string.IsNullOrWhiteSpace(SelectedSql) ? Sql : SelectedSql;
        IReadOnlyList<string> batches = _provider.SplitBatches(sql);
        if (_connection is null || batches.Count == 0)
        {
            return;
        }

        // Close the reader of the last run before the next run uses the connection.
        await CloseRunAsync();
        Status = "Running…";
        Stopwatch stopwatch = Stopwatch.StartNew();
        try
        {
            QueryRunViewModel run = await QueryRunViewModel.ExecuteAsync(_connection, batches, cancellationToken);
            _duration = stopwatch.Elapsed;
            if (run.ResultSets.Count > 0)
            {
                run.ResultSets[^1].RowsLoaded += OnRowsLoaded;
            }

            _resultTableName = table?.Name;
            Run = run;
            UpdateRunStatus();

            // A batch without rows can be DDL, for example CREATE TABLE. A reload collapses the tree,
            // so a run where every batch returned rows does not reload it.
            if (run.ResultSets.Count != run.BatchCount)
            {
                await LoadSchemaAsync(_connection, cancellationToken);
            }
        }
        catch (DbException exception)
        {
            Status = $"Error: {exception.Message}";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Status = "Cancelled.";
        }
    }

    private void OnRowsLoaded(object? sender, EventArgs e)
    {
        UpdateRunStatus();
    }

    private void UpdateRunStatus()
    {
        if (Run is null)
        {
            return;
        }

        List<string> parts = [];
        if (Run.Error is not null)
        {
            parts.Add(Run.BatchCount > 1
                ? $"Error in statement {Run.Error.BatchIndex + 1}: {Run.Error.Message}"
                : $"Error: {Run.Error.Message}");
        }

        if (Run.ResultSets.Count == 1)
        {
            ResultSetViewModel result = Run.ResultSets[0];
            parts.Add($"{result.Rows.Count:N0} rows{(result.IsComplete ? "" : " (scroll to load more)")}");
        }
        else if (Run.ResultSets.Count > 1)
        {
            parts.Add($"{Run.ResultSets.Count} results{(Run.ResultSets[^1].IsComplete ? "" : " (scroll the last result to load more)")}");
        }

        if (Run.Error is null && (Run.RecordsAffected > 0 || Run.ResultSets.Count == 0))
        {
            parts.Add($"{Run.RecordsAffected:N0} rows affected");
        }

        parts.Add($"{_duration.TotalMilliseconds:N0} ms");

        string? loadError = Run.ResultSets.Count > 0 ? Run.ResultSets[^1].LoadError : null;
        if (loadError is not null)
        {
            parts.Add($"Error: {loadError}");
        }

        Status = string.Join(" · ", parts);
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

    private async Task CloseRunAsync()
    {
        if (Run is not null)
        {
            if (Run.ResultSets.Count > 0)
            {
                Run.ResultSets[^1].RowsLoaded -= OnRowsLoaded;
            }

            await Run.DisposeAsync();
            Run = null;
        }
    }

    private async Task CloseAsync()
    {
        await CloseRunAsync();
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
            _connection = null;
            RunCommand.NotifyCanExecuteChanged();
            ExportSchemaCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(IsDatabaseOpen));
        }

        SchemaNodes.Clear();
    }
}