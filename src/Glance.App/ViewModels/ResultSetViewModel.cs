using System.Collections.ObjectModel;

using Glance.Core.Query;

namespace Glance.App.ViewModels;

/// <summary>
/// 1 result set of a run. If it has an open reader, the rows load page by page when the grid asks for more.
/// </summary>
public sealed class ResultSetViewModel
{
    private const int PageSize = 500;

    private readonly QueryResultReader? _reader;
    private bool _isLoading;

    /// <param name="columns">The columns.</param>
    /// <param name="rows">The rows that are already read.</param>
    /// <param name="reader">The open reader for more rows, or <see langword="null"/> if all rows are read.</param>
    public ResultSetViewModel(IReadOnlyList<ResultColumn> columns, IEnumerable<object?[]> rows, QueryResultReader? reader)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);
        Columns = columns;
        foreach (object?[] values in rows)
        {
            Rows.Add(new ResultRow(values));
        }

        _reader = reader;
    }

    /// <summary>
    /// Raised after a page loads or fails to load.
    /// </summary>
    public event EventHandler? RowsLoaded;

    public IReadOnlyList<ResultColumn> Columns { get; }

    public ObservableCollection<ResultRow> Rows { get; } = [];

    public bool IsComplete => _reader?.IsComplete ?? true;

    /// <summary>
    /// The error of the last page load, or <see langword="null"/>.
    /// </summary>
    public string? LoadError { get; private set; }

    /// <summary>
    /// Loads the next page. Does nothing while a page loads or when all rows are loaded.
    /// </summary>
    public async Task LoadMoreAsync()
    {
        if (_isLoading || IsComplete)
        {
            return;
        }

        try
        {
            await AddPageAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            // Also an error that is not of the database. The grid calls this method, so an exception would stop the app.
            LoadError = exception.Message;
        }

        RowsLoaded?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Loads all rows that are not loaded yet, for example before an export.
    /// </summary>
    public async Task LoadAllAsync(CancellationToken cancellationToken)
    {
        while (!IsComplete)
        {
            await AddPageAsync(cancellationToken);
        }

        RowsLoaded?.Invoke(this, EventArgs.Empty);
    }

    internal async Task AddPageAsync(CancellationToken cancellationToken)
    {
        if (_reader is null)
        {
            return;
        }

        _isLoading = true;
        try
        {
            IReadOnlyList<object?[]> page = await _reader.ReadPageAsync(PageSize, cancellationToken);
            foreach (object?[] values in page)
            {
                Rows.Add(new ResultRow(values));
            }
        }
        finally
        {
            _isLoading = false;
        }
    }
}