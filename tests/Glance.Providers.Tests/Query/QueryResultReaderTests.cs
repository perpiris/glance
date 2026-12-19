using System.Data.Common;

using Glance.Core.Providers;
using Glance.Core.Query;
using Glance.Providers.Sqlite;

using Xunit;

namespace Glance.Providers.Tests.Query;

public class QueryResultReaderTests
{
    private static readonly ConnectionProfile Memory = new("Memory", "sqlite", ":memory:");

    private readonly SqliteProvider _provider = new();

    [Fact]
    public async Task ReadPageAsyncReadsTheRowsPageByPage()
    {
        await using DbConnection connection = await OpenMemoryAsync();
        await using QueryResultReader result = await QueryResultReader.ExecuteAsync(
            connection,
            """
            WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 2500)
            SELECT i AS id, 'row ' || i AS name FROM n
            """,
            TestContext.Current.CancellationToken);

        Assert.Equal(["id", "name"], result.Columns.Select(c => c.Name));

        List<int> pageSizes = [];
        while (!result.IsComplete)
        {
            IReadOnlyList<object?[]> page = await result.ReadPageAsync(1000, TestContext.Current.CancellationToken);
            pageSizes.Add(page.Count);
        }

        Assert.Equal([1000, 1000, 500], pageSizes);
    }

    [Fact]
    public async Task ReadPageAsyncReturnsNullForADatabaseNull()
    {
        await using DbConnection connection = await OpenMemoryAsync();
        await using QueryResultReader result = await QueryResultReader.ExecuteAsync(
            connection, "SELECT NULL AS a, 1 AS b", TestContext.Current.CancellationToken);

        IReadOnlyList<object?[]> page = await result.ReadPageAsync(10, TestContext.Current.CancellationToken);

        object?[] row = Assert.Single(page);
        Assert.Null(row[0]);
        Assert.Equal(1L, row[1]);
    }

    [Fact]
    public async Task ExecuteAsyncReportsRecordsAffectedForStatementsWithoutRows()
    {
        await using DbConnection connection = await OpenMemoryAsync();
        await using QueryResultReader result = await QueryResultReader.ExecuteAsync(
            connection,
            "CREATE TABLE t (x INTEGER); INSERT INTO t (x) VALUES (1), (2), (3);",
            TestContext.Current.CancellationToken);

        Assert.Empty(result.Columns);
        Assert.True(result.IsComplete);
        Assert.Equal(3, result.RecordsAffected);
    }

    [Fact]
    public async Task ExecuteAsyncThrowsWhenTheTokenIsCancelled()
    {
        await using DbConnection connection = await OpenMemoryAsync();
        using CancellationTokenSource cancellation = new();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => QueryResultReader.ExecuteAsync(connection, "SELECT 1", cancellation.Token));
    }

    private async Task<DbConnection> OpenMemoryAsync()
    {
        DbConnection connection = _provider.CreateConnection(Memory, isReadOnly: false);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        return connection;
    }
}