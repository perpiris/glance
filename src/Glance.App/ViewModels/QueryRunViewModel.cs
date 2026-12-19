using System.Data.Common;

using Glance.Core.Query;

namespace Glance.App.ViewModels;

/// <summary>
/// The results of 1 run: 1 <see cref="ResultSetViewModel"/> for each batch that returned rows.
/// </summary>
public sealed class QueryRunViewModel : IAsyncDisposable
{
    private readonly QueryRunResult _run;

    private QueryRunViewModel(QueryRunResult run, IReadOnlyList<ResultSetViewModel> resultSets, int batchCount)
    {
        _run = run;
        ResultSets = resultSets;
        BatchCount = batchCount;
    }

    public IReadOnlyList<ResultSetViewModel> ResultSets { get; }

    public int BatchCount { get; }

    public int RecordsAffected => _run.RecordsAffected;

    public QueryError? Error => _run.Error;

    /// <summary>
    /// Runs the batches and loads the first page of the last result set.
    /// </summary>
    /// <param name="connection">The open connection.</param>
    /// <param name="transaction">The open transaction of the connection, or <see langword="null"/> for none.</param>
    /// <param name="batches">The SQL batches.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    public static async Task<QueryRunViewModel> ExecuteAsync(
        DbConnection connection, DbTransaction? transaction, IReadOnlyList<string> batches, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batches);

        QueryRunResult run = await QueryRunner.RunAsync(connection, transaction, batches, cancellationToken);
        try
        {
            List<ResultSetViewModel> resultSets = [.. run.Completed
                .Where(r => r.Columns.Count > 0)
                .Select(r => new ResultSetViewModel(r.Columns, r.Rows, reader: null))];

            if (run.Last is { Columns.Count: > 0 } last)
            {
                ResultSetViewModel paged = new(last.Columns, [], last);
                await paged.AddPageAsync(cancellationToken);
                resultSets.Add(paged);
            }

            return new QueryRunViewModel(run, resultSets, batches.Count);
        }
        catch
        {
            await run.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _run.DisposeAsync();
    }
}