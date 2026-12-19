using System.Data.Common;

using Glance.Core.Providers;
using Glance.Core.Query;
using Glance.Providers.Sqlite;

using Xunit;

namespace Glance.Providers.Tests.Sqlite;

public class QuoteIdentifierTests
{
    private readonly SqliteProvider _provider = new();

    [Theory]
    [InlineData("albums", "\"albums\"")]
    [InlineData("my table", "\"my table\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    public void QuotesTheName(string name, string expected)
    {
        Assert.Equal(expected, _provider.QuoteIdentifier(name));
    }

    [Theory]
    [InlineData("select")]
    [InlineData("it's a \"table\"")]
    [InlineData("x\"; DROP TABLE keep; --")]
    public async Task AQuotedNameSelectsFromThatTableOnly(string name)
    {
        await using DbConnection connection = _provider.CreateConnection(new ConnectionProfile("Memory", "sqlite", ":memory:"), isReadOnly: false);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        string table = _provider.QuoteIdentifier(name);
        await using (QueryRunResult setup = await QueryRunner.RunAsync(
            connection,
            [$"CREATE TABLE {table} (x INTEGER)", $"INSERT INTO {table} VALUES (7)", "CREATE TABLE keep (y INTEGER)"],
            TestContext.Current.CancellationToken))
        {
            Assert.Null(setup.Error);
        }

        await using QueryRunResult run = await QueryRunner.RunAsync(
            connection, _provider.SplitBatches($"SELECT * FROM {table}"), TestContext.Current.CancellationToken);

        Assert.Null(run.Error);
        Assert.Empty(run.Completed);
        Assert.NotNull(run.Last);
        IReadOnlyList<object?[]> page = await run.Last.ReadPageAsync(10, TestContext.Current.CancellationToken);
        Assert.Equal(7L, Assert.Single(page)[0]);
    }
}