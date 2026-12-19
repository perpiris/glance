using System.Data.Common;
using System.Diagnostics;

using Glance.Core.Export;
using Glance.Core.History;
using Glance.Core.Mvvm;
using Glance.Core.Providers;
using Glance.Core.Schema;

namespace Glance.App.ViewModels;

/// <summary>
/// 1 query tab: its editor text, its runs and its own connection, as a query window in SSMS.
/// </summary>
public sealed class QueryTabViewModel : ObservableObject, IAsyncDisposable
{
    private readonly IDatabaseProvider _provider;
    private readonly DbConnection _connection;
    private readonly string _dataSource;
    private readonly QueryHistory _history;
    private readonly Func<string, IReadOnlyList<FileTypeChoice>, Task<string?>> _pickSaveFile;
    private TimeSpan _duration;
    private SchemaObject? _tableToOpen;
    private string? _resultTableName;

    /// <param name="header">The text of the tab.</param>
    /// <param name="sql">The first text of the editor.</param>
    /// <param name="provider">The provider of the database.</param>
    /// <param name="connection">An open connection that only this tab uses. The tab disposes it.</param>
    /// <param name="dataSource">The database, for the history.</param>
    /// <param name="history">Gets each run.</param>
    /// <param name="pickSaveFile">Asks the user where to save an export. See <see cref="MainViewModel"/>.</param>
    public QueryTabViewModel(
        string header,
        string sql,
        IDatabaseProvider provider,
        DbConnection connection,
        string dataSource,
        QueryHistory history,
        Func<string, IReadOnlyList<FileTypeChoice>, Task<string?>> pickSaveFile)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(pickSaveFile);
        Header = header;
        Sql = sql;
        _provider = provider;
        _connection = connection;
        _dataSource = dataSource;
        _history = history;
        _pickSaveFile = pickSaveFile;
        RunCommand = new AsyncRelayCommand(RunAsync);
        ExportDataCommand = new AsyncRelayCommand(ExportDataAsync, () => Run is { ResultSets.Count: > 0 });
    }

    /// <summary>
    /// Raised after a run that can change the schema, for example with <c>CREATE TABLE</c>.
    /// </summary>
    public event EventHandler? SchemaChanged;

    public string Header { get; }

    /// <summary>
    /// Runs <see cref="SelectedSql"/> if it is not empty, else <see cref="Sql"/>.
    /// </summary>
    public AsyncRelayCommand RunCommand { get; }

    /// <summary>
    /// Saves all rows of the last result set as CSV, JSON or INSERT statements. The file extension selects the format.
    /// </summary>
    public AsyncRelayCommand ExportDataCommand { get; }

    /// <summary>
    /// The text of the editor.
    /// </summary>
    public string Sql { get; set; }

    /// <summary>
    /// The selected text of the editor.
    /// </summary>
    public string SelectedSql { get; set; } = "";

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
    } = "";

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

    public async ValueTask DisposeAsync()
    {
        await CloseRunAsync();
        await _connection.DisposeAsync();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        SchemaObject? table = _tableToOpen;
        _tableToOpen = null;
        string sql = table is not null
            ? $"SELECT * FROM {_provider.QuoteIdentifier(table.Name)}"
            : string.IsNullOrWhiteSpace(SelectedSql) ? Sql : SelectedSql;
        IReadOnlyList<string> batches = _provider.SplitBatches(sql);
        if (batches.Count == 0)
        {
            return;
        }

        // Close the reader of the last run before the next run uses the connection.
        await CloseRunAsync();
        Status = "Running…";
        DateTimeOffset started = DateTimeOffset.Now;
        Stopwatch stopwatch = Stopwatch.StartNew();
        string? error = null;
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
            error = run.Error?.Message;
            UpdateRunStatus();

            // A batch without rows can be DDL, for example CREATE TABLE. A reload collapses the tree,
            // so a run where every batch returned rows does not ask for it.
            if (run.ResultSets.Count != run.BatchCount)
            {
                SchemaChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (DbException exception)
        {
            error = exception.Message;
            Status = $"Error: {exception.Message}";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            error = "Cancelled.";
            Status = "Cancelled.";
        }

        await AddHistoryAsync(new HistoryEntry(started, _dataSource, sql, (long)stopwatch.Elapsed.TotalMilliseconds, error));
    }

    /// <summary>
    /// Saves the run in the history. A failure here does not stop the user, so it only shows in the status line.
    /// </summary>
    private async Task AddHistoryAsync(HistoryEntry entry)
    {
        try
        {
            await _history.AddAsync(entry, CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status += $" · Cannot save the history: {exception.Message}";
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
}