using Glance.Providers.Sqlite;

using Xunit;

namespace Glance.Providers.Tests.Sqlite;

public class SplitBatchesTests
{
    private readonly SqliteProvider _provider = new();

    [Fact]
    public void SplitsOnSemicolons()
    {
        Assert.Equal(["SELECT 1;", "SELECT 2;"], _provider.SplitBatches("SELECT 1; SELECT 2;"));
    }

    [Fact]
    public void KeepsTheLastStatementWithoutASemicolon()
    {
        Assert.Equal(["SELECT 1;", "SELECT 2"], _provider.SplitBatches("SELECT 1;\nSELECT 2"));
    }

    [Fact]
    public void IgnoresSemicolonsInStringsAndComments()
    {
        string sql = """
            SELECT 'a;b' AS "x;y"; -- comment; with a semicolon
            SELECT 2 /* block; comment */;
            """;

        Assert.Equal(2, _provider.SplitBatches(sql).Count);
    }

    [Fact]
    public void KeepsATriggerBodyInOneBatch()
    {
        string sql = """
            CREATE TRIGGER t AFTER INSERT ON a
            BEGIN
                UPDATE b SET n = n + 1;
                DELETE FROM c;
            END;
            SELECT 1;
            """;

        IReadOnlyList<string> batches = _provider.SplitBatches(sql);

        Assert.Equal(2, batches.Count);
        Assert.EndsWith("END;", batches[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n  ")]
    [InlineData(";;")]
    public void ReturnsNoBatchesForEmptyText(string sql)
    {
        Assert.Empty(_provider.SplitBatches(sql));
    }
}