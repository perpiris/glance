using Glance.Providers.SqlServer;

using Xunit;

namespace Glance.Providers.Tests.SqlServer;

public class SplitBatchesTests
{
    private readonly SqlServerProvider _provider = new();

    [Fact]
    public void SplitsOnGoLines()
    {
        string sql = "CREATE TABLE a (n int);\nGO\nCREATE VIEW v AS SELECT n FROM a;\ngo\nSELECT 1;";

        Assert.Equal(["CREATE TABLE a (n int);", "CREATE VIEW v AS SELECT n FROM a;", "SELECT 1;"], _provider.SplitBatches(sql));
    }

    [Fact]
    public void KeepsManyStatementsInOneBatch()
    {
        Assert.Equal(["SELECT 1; SELECT 2;\r\nPRINT 'x';"], _provider.SplitBatches("SELECT 1; SELECT 2;\r\nPRINT 'x';\r\n"));
    }

    [Fact]
    public void AcceptsSpacesACommentAndWindowsLineEnds()
    {
        Assert.Equal(["SELECT 1", "SELECT 2"], _provider.SplitBatches("SELECT 1\r\n   GO   -- the end of batch 1\r\nSELECT 2"));
    }

    [Fact]
    public void RepeatsTheBatchForAGoCount()
    {
        Assert.Equal(["INSERT INTO a VALUES (1);", "INSERT INTO a VALUES (1);", "INSERT INTO a VALUES (1);"], _provider.SplitBatches("INSERT INTO a VALUES (1);\nGO 3"));
    }

    [Theory]
    [InlineData("SELECT 'a\nGO\nb'")]
    [InlineData("SELECT 1 AS [x\nGO\ny]")]
    [InlineData("SELECT 1 AS \"x\nGO\ny\"")]
    [InlineData("SELECT 1 /* a\nGO\nb */")]
    [InlineData("SELECT 1 /* a /* nested */\nGO\nb */")]
    [InlineData("SELECT 'it''s\nGO\nok'")]
    public void DoesNotSplitInStringsNamesAndComments(string sql)
    {
        Assert.Equal([sql], _provider.SplitBatches(sql));
    }

    [Theory]
    [InlineData("SELECT 1 GO")]
    [InlineData("SELECT 1\nGOTO label")]
    [InlineData("SELECT 1\nGO;")]
    [InlineData("SELECT 1 -- comment\nGO x")]
    public void SplitsOnlyOnAGoLine(string sql)
    {
        Assert.Single(_provider.SplitBatches(sql));
    }

    [Fact]
    public void SplitsAfterALineComment()
    {
        Assert.Equal(["SELECT 1 -- comment", "SELECT 2"], _provider.SplitBatches("SELECT 1 -- comment\nGO\nSELECT 2"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("GO")]
    [InlineData("  \nGO\n\nGO\n")]
    [InlineData(";\nGO")]
    public void ReturnsNoBatchesForEmptyText(string sql)
    {
        Assert.Empty(_provider.SplitBatches(sql));
    }
}