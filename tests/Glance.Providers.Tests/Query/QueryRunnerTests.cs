using System.Data.Common;

using Glance.Core.Providers;
using Glance.Core.Query;
using Glance.Providers.Sqlite;

using Xunit;

namespace Glance.Providers.Tests.Query;

public class QueryRunnerTests
{
    private static readonly ConnectionProfile Memory = new("Memory", "sqlite", ":memory:");

    private readonly SqliteProvider _provider = new();

    [Fact]
    public async Task RunAsyncReturnsAResultForEveryBatch()
    {
        await using DbConnection connection = await OpenMemoryAsync();

        await using QueryRunResult run = await RunAsync(connection, "SELECT 1 AS a; SELECT 2 AS b, 3 AS c;");

        StatementResult first = Assert.Single(run.Completed);
        Assert.Equal(["a"], first.Columns.Select(c => c.Name));
        Assert.Equal(1L, Assert.Single(first.Rows)[0]);

        Assert.NotNull(run.Last);
        Assert.Equal(["b", "c"], run.Last.Columns.Select(c => c.Name));
        Assert.Null(run.Error);
    }

    [Fact]
    public async Task RunAsyncRunsStatementsWithoutRowsInOrder()
    {
        await using DbConnection connection = await OpenMemoryAsync();

        await using QueryRunResult run = await RunAsync(
            connection,
            "CREATE TABLE t (x INTEGER); INSERT INTO t (x) VALUES (1), (2), (3); SELECT COUNT(*) AS n FROM t;");

        Assert.Equal(2, run.Completed.Count);
        Assert.Equal(3, run.RecordsAffected);
        Assert.NotNull(run.Last);
        IReadOnlyList<object?[]> page = await run.Last.ReadPageAsync(10, TestContext.Current.CancellationToken);
        Assert.Equal(3L, Assert.Single(page)[0]);
    }

    [Fact]
    public async Task RunAsyncStopsAtTheFailedBatchAndKeepsTheBatchesBefore()
    {
        await using DbConnection connection = await OpenMemoryAsync();

        await using QueryRunResult run = await RunAsync(
            connection,
            "CREATE TABLE t (x INTEGER); INSERT INTO missing VALUES (1); INSERT INTO t VALUES (1);");

        Assert.NotNull(run.Error);
        Assert.Equal(1, run.Error.BatchIndex);
        Assert.Single(run.Completed);
        Assert.Null(run.Last);

        // The CREATE TABLE before the error ran, and the INSERT after the error did not run.
        await using QueryRunResult check = await RunAsync(connection, "SELECT COUNT(*) FROM t");
        Assert.NotNull(check.Last);
        IReadOnlyList<object?[]> page = await check.Last.ReadPageAsync(10, TestContext.Current.CancellationToken);
        Assert.Equal(0L, Assert.Single(page)[0]);
    }

    private async Task<QueryRunResult> RunAsync(DbConnection connection, string sql)
    {
        return await QueryRunner.RunAsync(connection, _provider.SplitBatches(sql), TestContext.Current.CancellationToken);
    }

    private async Task<DbConnection> OpenMemoryAsync()
    {
        DbConnection connection = _provider.CreateConnection(Memory, isReadOnly: false);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        return connection;
    }
}