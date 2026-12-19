using System.Data.Common;

namespace Glance.Core.Query;

public static class QueryRunner
{
    private const int ReadPageSize = 1000;

    /// <summary>
    /// Runs the batches in order, each as its own command.
    /// </summary>
    /// <remarks>
    /// The rows of every batch except the last are read completely before the next batch runs, as in SSMS.
    /// The last batch keeps its reader open, so a large result loads page by page.
    /// If a batch fails, the run stops. The batches before it stay done, because each batch commits on its own.
    /// </remarks>
    public static Task<QueryRunResult> RunAsync(DbConnection connection, IReadOnlyList<string> batches, CancellationToken cancellationToken)
    {
        return RunAsync(connection, null, batches, cancellationToken);
    }

    /// <summary>
    /// Runs the batches in order in a transaction, each as its own command.
    /// </summary>
    /// <remarks>
    /// As <see cref="RunAsync(DbConnection, IReadOnlyList{string}, CancellationToken)"/>, but with a transaction the
    /// batches commit only when the caller commits the transaction.
    /// </remarks>
    /// <param name="connection">The open connection.</param>
    /// <param name="transaction">The open transaction of the connection, or <see langword="null"/> for none.</param>
    /// <param name="batches">The SQL batches, as <c>IDatabaseProvider.SplitBatches</c> returns them.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    public static async Task<QueryRunResult> RunAsync(
        DbConnection connection, DbTransaction? transaction, IReadOnlyList<string> batches, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batches);

        List<StatementResult> completed = [];
        for (int i = 0; i < batches.Count; i++)
        {
            QueryResultReader reader;
            try
            {
                reader = await QueryResultReader.ExecuteAsync(connection, transaction, batches[i], cancellationToken);
            }
            catch (DbException exception)
            {
                return new QueryRunResult(completed, null, new QueryError(i, exception));
            }

            if (i == batches.Count - 1)
            {
                return new QueryRunResult(completed, reader, null);
            }

            await using (reader)
            {
                try
                {
                    List<object?[]> rows = [];
                    while (!reader.IsComplete)
                    {
                        rows.AddRange(await reader.ReadPageAsync(ReadPageSize, cancellationToken));
                    }

                    completed.Add(new StatementResult(reader.Columns, rows, reader.RecordsAffected));
                }
                catch (DbException exception)
                {
                    return new QueryRunResult(completed, null, new QueryError(i, exception));
                }
            }
        }

        return new QueryRunResult(completed, null, null);
    }
}