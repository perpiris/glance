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
    private readonly QueryHistory _history;
    private readonly Func<string, IReadOnlyList<FileTypeChoice>, Task<string?>> _pickSaveFile;
    private readonly Func<string, Task<TransactionChoice>> _askToEndTransaction;
    private DbTransaction? _transaction;
    private bool _hasSchemaChangeInTransaction;
    private TimeSpan _duration;
    private SchemaObject? _tableToOpen;
    private string? _resultTableName;

    /// <param name="name">The name of the tab, for example "Query 2".</param>
    /// <param name="sql">The first text of the editor.</param>
    /// <param name="database">The database of the tab.</param>
    /// <param name="provider">The provider of the database.</param>
    /// <param name="connection">An open connection to the database that only this tab uses. The tab disposes it.</param>
    /// <param name="history">Gets each run.</param>
    /// <param name="pickSaveFile">Asks the user where to save an export. See <see cref="MainViewModel"/>.</param>
    /// <param name="askToEndTransaction">
    /// Asks the user to commit or roll back the open transaction of the tab. Gets the tab header.
    /// </param>
    public QueryTabViewModel(
        string name,
        string sql,
        DatabaseViewModel database,
        IDatabaseProvider provider,
        DbConnection connection,
        QueryHistory history,
        Func<string, IReadOnlyList<FileTypeChoice>, Task<string?>> pickSaveFile,
        Func<string, Task<TransactionChoice>> askToEndTransaction)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(pickSaveFile);
        ArgumentNullException.ThrowIfNull(askToEndTransaction);
        Name = name;
        Database = database;
        Sql = sql;
        _provider = provider;
        _connection = connection;
        _history = history;
        _pickSaveFile = pickSaveFile;
        _askToEndTransaction = askToEndTransaction;
        RunCommand = new AsyncRelayCommand(RunAsync);
        ExportDataCommand = new AsyncRelayCommand(ExportDataAsync, () => Run is { ResultSets.Count: > 0 });
        CommitCommand = new AsyncRelayCommand(_ => EndTransactionAsync(commit: true), () => IsTransactionOpen);
        RollbackCommand = new AsyncRelayCommand(_ => EndTransactionAsync(commit: false), () => IsTransactionOpen);
    }

    /// <summary>
    /// Raised after a run that can change the schema, for example with <c>CREATE TABLE</c>.
    /// </summary>
    public event EventHandler? SchemaChanged;

    /// <summary>
    /// The name of the tab, for example "Query 2".
    /// </summary>
    public string Name { get; }

    public DatabaseViewModel Database { get; }

    /// <summary>
    /// The text of the tab: the name and the database.
    /// </summary>
    public string Header => $"{Name} · {Database.Profile.Name}";

    /// <summary>
    /// Runs <see cref="SelectedSql"/> if it is not empty, else <see cref="Sql"/>.
    /// </summary>
    public AsyncRelayCommand RunCommand { get; }

    /// <summary>
    /// Saves all rows of the last result set as CSV, JSON or INSERT statements. The file extension selects the format.
    /// </summary>
    public AsyncRelayCommand ExportDataCommand { get; }

    public AsyncRelayCommand CommitCommand { get; }

    public AsyncRelayCommand RollbackCommand { get; }

    /// <summary>
    /// In manual-commit mode, the first run starts a transaction, and the changes stay until <see cref="CommitCommand"/>
    /// or <see cref="RollbackCommand"/>. Else each run commits at once.
    /// </summary>
    public bool IsManualCommit
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool IsTransactionOpen
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                CommitCommand.NotifyCanExecuteChanged();
                RollbackCommand.NotifyCanExecuteChanged();
            }
        }
    }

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

    /// <summary>
    /// The message at the left of the status bar.
    /// </summary>
    public string Status
    {
        get;
        private set => SetProperty(ref field, value);
    } = "";

    public QueryStatusKind StatusKind
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>
    /// The rows of the last run, for example "59 rows" or "1 rows affected", or empty.
    /// </summary>
    public string RowsText
    {
        get;
        private set => SetProperty(ref field, value);
    } = "";

    /// <summary>
    /// The time of the last run, for example "12 ms", or empty.
    /// </summary>
    public string DurationText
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

    /// <summary>
    /// Turns manual-commit mode on or off. To turn it off while a transaction is open, the user must commit or roll back.
    /// </summary>
    public async Task SetManualCommitAsync(bool isManualCommit)
    {
        if (!isManualCommit && !await TryEndTransactionAsync())
        {
            return;
        }

        IsManualCommit = isManualCommit;
    }

    /// <summary>
    /// If a transaction is open, asks the user to commit or roll back.
    /// </summary>
    /// <returns><see langword="false"/> if the user cancels, or if the commit fails. The transaction then stays open.</returns>
    public async Task<bool> TryEndTransactionAsync()
    {
        if (_transaction is null)
        {
            return true;
        }

        TransactionChoice choice = await _askToEndTransaction(Header);
        return choice != TransactionChoice.Cancel && await EndTransactionAsync(choice == TransactionChoice.Commit);
    }

    /// <summary>
    /// Closes the tab without a question: an open transaction rolls back.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await CloseRunAsync();
        if (_transaction is not null)
        {
            await _transaction.DisposeAsync();
        }

        await _connection.DisposeAsync();
    }

    /// <returns><see langword="false"/> if the commit fails and the transaction stays open.</returns>
    private async Task<bool> EndTransactionAsync(bool commit)
    {
        if (_transaction is null)
        {
            return true;
        }

        // A result that is not read to the end keeps its statement open, and SQLite cannot end the transaction then.
        bool closedResult = Run is { ResultSets.Count: > 0 } run && !run.ResultSets[^1].IsComplete;
        if (closedResult)
        {
            await CloseRunAsync();
        }

        try
        {
            if (commit)
            {
                await _transaction.CommitAsync();
            }
            else
            {
                await _transaction.RollbackAsync();
            }

            SetStatus(QueryStatusKind.Success, commit ? "Committed." : "Rolled back.");
        }
        catch (DbException exception) when (commit && _provider.IsLockError(exception))
        {
            // The changes are not lost: the transaction stays open, and the user can commit again.
            SetStatus(QueryStatusKind.Error, "Cannot commit: another tab reads the database. Run a new query in that tab or close it, then commit again.");
            return false;
        }
        catch (Exception exception)
        {
            // For example, the SQL text itself ended the transaction with COMMIT or ROLLBACK.
            SetStatus(QueryStatusKind.Error, $"Error: {exception.Message}");
        }

        if (closedResult)
        {
            Status += " The open result was closed first.";
        }

        await _transaction.DisposeAsync();
        _transaction = null;
        IsTransactionOpen = false;
        if (_hasSchemaChangeInTransaction)
        {
            _hasSchemaChangeInTransaction = false;
            SchemaChanged?.Invoke(this, EventArgs.Empty);
        }

        return true;
    }

    /// <summary>
    /// The message of the database, with a hint for a lock.
    /// </summary>
    private string DescribeError(DbException exception)
    {
        return _provider.IsLockError(exception)
            ? $"{exception.Message}. Another tab has a transaction or an open result. Commit or roll back in that tab, or run a new query there."
            : exception.Message;
    }

    // With the schema if the object has one, for example [sales].[Orders].
    private string QuoteName(SchemaObject table)
    {
        string name = _provider.QuoteIdentifier(table.Name);
        return table.Schema is { } schema ? $"{_provider.QuoteIdentifier(schema)}.{name}" : name;
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        SchemaObject? table = _tableToOpen;
        _tableToOpen = null;
        string sql = table is not null
            ? $"SELECT * FROM {QuoteName(table)}"
            : string.IsNullOrWhiteSpace(SelectedSql) ? Sql : SelectedSql;
        IReadOnlyList<string> batches = _provider.SplitBatches(sql);
        if (batches.Count == 0)
        {
            return;
        }

        // Close the reader of the last run before the next run uses the connection.
        await CloseRunAsync();
        SetStatus(QueryStatusKind.Running, "Executing query…");
        RowsText = "";
        DurationText = "";
        DateTimeOffset started = DateTimeOffset.Now;
        Stopwatch stopwatch = Stopwatch.StartNew();
        string? error = null;
        try
        {
            if (IsManualCommit && _transaction is null)
            {
                _transaction = await _connection.BeginTransactionAsync(cancellationToken);
                IsTransactionOpen = true;
            }

            QueryRunViewModel run = await QueryRunViewModel.ExecuteAsync(_connection, _transaction, batches, cancellationToken);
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
            // so a run where every batch returned rows does not ask for it. The schema connection sees
            // the changes of a transaction only after the commit.
            if (run.ResultSets.Count != run.BatchCount)
            {
                if (_transaction is null)
                {
                    SchemaChanged?.Invoke(this, EventArgs.Empty);
                }
                else
                {
                    _hasSchemaChangeInTransaction = true;
                }
            }
        }
        catch (DbException exception)
        {
            error = exception.Message;
            SetStatus(QueryStatusKind.Error, $"Error: {DescribeError(exception)}");
            DurationText = FormatDuration(stopwatch.Elapsed);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            error = "Cancelled.";
            SetStatus(QueryStatusKind.Cancelled, "Cancelled.");
        }
        catch (Exception exception)
        {
            // Not an error of the database, for example a value that the driver cannot read. The app does not stop.
            error = exception.Message;
            SetStatus(QueryStatusKind.Error, $"Error: {exception.Message}");
            DurationText = FormatDuration(stopwatch.Elapsed);
        }

        await AddHistoryAsync(new HistoryEntry(
            started, Database.Profile.DataSource, sql, (long)stopwatch.Elapsed.TotalMilliseconds, error, Database.Profile.ProviderId, Database.Profile.Name));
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
            SetStatus(QueryStatusKind.Running, "Exporting…");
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

            SetStatus(QueryStatusKind.Success, $"Exported {result.Rows.Count:N0} rows to {path}");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus(QueryStatusKind.Error, $"Error: {exception.Message}");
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

        string? loadError = Run.ResultSets.Count > 0 ? Run.ResultSets[^1].LoadError : null;
        if (Run.Error is not null)
        {
            SetStatus(QueryStatusKind.Error, Run.BatchCount > 1
                ? $"Error in statement {Run.Error.BatchIndex + 1}: {DescribeError(Run.Error.Exception)}"
                : $"Error: {DescribeError(Run.Error.Exception)}");
        }
        else if (loadError is not null)
        {
            SetStatus(QueryStatusKind.Error, $"Error: {loadError}");
        }
        else
        {
            SetStatus(QueryStatusKind.Success, "Query executed successfully.");
        }

        List<string> rows = [];
        if (Run.ResultSets.Count == 1)
        {
            ResultSetViewModel result = Run.ResultSets[0];
            // "+" means that more rows load when the user scrolls.
            rows.Add($"{result.Rows.Count:N0}{(result.IsComplete ? "" : "+")} rows");
        }
        else if (Run.ResultSets.Count > 1)
        {
            rows.Add($"{Run.ResultSets.Count} results");
        }

        if (Run.Error is null && (Run.RecordsAffected > 0 || Run.ResultSets.Count == 0))
        {
            rows.Add($"{Run.RecordsAffected:N0} rows affected");
        }

        RowsText = string.Join(" · ", rows);
        DurationText = FormatDuration(_duration);
    }

    internal static string FormatDuration(TimeSpan duration)
    {
        return duration.TotalSeconds < 1
            ? $"{duration.TotalMilliseconds:N0} ms"
            : $"{duration.TotalSeconds:N2} s";
    }

    private void SetStatus(QueryStatusKind kind, string message)
    {
        StatusKind = kind;
        Status = message;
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