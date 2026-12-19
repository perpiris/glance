namespace Glance.Core.Query;

/// <summary>
/// The result of <see cref="QueryRunner.RunAsync(System.Data.Common.DbConnection, System.Data.Common.DbTransaction?, IReadOnlyList{string}, CancellationToken)"/>.
/// </summary>
public sealed class QueryRunResult : IAsyncDisposable
{
    public QueryRunResult(IReadOnlyList<StatementResult> completed, QueryResultReader? last, QueryError? error)
    {
        ArgumentNullException.ThrowIfNull(completed);
        Completed = completed;
        Last = last;
        Error = error;
    }

    /// <summary>
    /// The batches before the last one, with all their rows read.
    /// </summary>
    public IReadOnlyList<StatementResult> Completed { get; }

    /// <summary>
    /// The open reader of the last batch, so its rows can load page by page.
    /// <see langword="null"/> if a batch failed or if there were no batches.
    /// </summary>
    public QueryResultReader? Last { get; }

    /// <summary>
    /// The error that stopped the run, or <see langword="null"/>. The batches before it ran.
    /// </summary>
    public QueryError? Error { get; }

    /// <summary>
    /// The total rows that the batches without a result set changed.
    /// </summary>
    public int RecordsAffected
    {
        get
        {
            int total = Completed.Where(r => r.Columns.Count == 0).Sum(r => Math.Max(r.RecordsAffected, 0));
            if (Last is { Columns.Count: 0 })
            {
                total += Math.Max(Last.RecordsAffected, 0);
            }

            return total;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Last is not null)
        {
            await Last.DisposeAsync();
        }
    }
}