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
    public static async Task<QueryRunResult> RunAsync(DbConnection connection, IReadOnlyList<string> batches, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batches);

        List<StatementResult> completed = [];
        for (int i = 0; i < batches.Count; i++)
        {
            QueryResultReader reader;
            try
            {
                reader = await QueryResultReader.ExecuteAsync(connection, batches[i], cancellationToken);
            }
            catch (DbException exception)
            {
                return new QueryRunResult(completed, null, new QueryError(i, exception.Message));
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
                    return new QueryRunResult(completed, null, new QueryError(i, exception.Message));
                }
            }
        }

        return new QueryRunResult(completed, null, null);
    }
}