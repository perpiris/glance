using Glance.Core.Sql;

using Xunit;

namespace Glance.Core.Tests.Sql;

public sealed class SqlFormatterTests
{
    [Fact]
    public void ASelectGetsAClauseOnEachLineAndAnItemOnEachLine()
    {
        string result = SqlFormatter.Format("select a.Title, b.Name from albums a join artists b on a.ArtistId = b.ArtistId where a.AlbumId > 10 and b.Name like 'A%' order by a.Title");

        Assert.Equal(
            """
            SELECT
                a.Title,
                b.Name
            FROM albums a
            JOIN artists b ON a.ArtistId = b.ArtistId
            WHERE a.AlbumId > 10
                AND b.Name LIKE 'A%'
            ORDER BY a.Title
            """.ReplaceLineEndings("\n"),
            result);
    }

    [Fact]
    public void DistinctStaysOnTheSelectLineAndFunctionsHaveNoSpace()
    {
        Assert.Equal(
            "SELECT DISTINCT\n    COUNT(*),\n    max(Total)\nFROM invoices",
            SqlFormatter.Format("SELECT DISTINCT COUNT( * ), max(Total) FROM invoices"));
    }

    [Fact]
    public void ASubqueryIsIndentedAndInListsStayOnTheLine()
    {
        Assert.Equal(
            "SELECT\n    Name\nFROM artists\nWHERE ArtistId IN (\n    SELECT\n        ArtistId\n    FROM albums\n)\n    AND Name NOT IN ('a', 'b')",
            SqlFormatter.Format("SELECT Name FROM artists WHERE ArtistId IN (SELECT ArtistId FROM albums) AND Name NOT IN ('a','b')"));
    }

    [Fact]
    public void BetweenKeepsItsAndAndLeftJoinIsOneClause()
    {
        Assert.Equal(
            "SELECT\n    *\nFROM a\nLEFT OUTER JOIN b ON a.id = b.id\nWHERE a.x BETWEEN 1 AND 5\n    OR a.y = 2",
            SqlFormatter.Format("select * from a left outer join b on a.id=b.id where a.x between 1 and 5 or a.y=2"));
    }

    [Fact]
    public void InsertUpdateAndDeleteStatementsAreSeparated()
    {
        Assert.Equal(
            "INSERT INTO t (a, b)\nVALUES\n    (1, 'x'),\n    (2, 'y');\n\nUPDATE t\nSET\n    a = 1,\n    b = 2\nWHERE a = 3;\n\nDELETE FROM t\nWHERE a = 1",
            SqlFormatter.Format("insert into t (a,b) values (1,'x'),(2,'y'); update t set a=1, b=2 where a=3; delete from t where a=1"));
    }

    [Fact]
    public void CommentsStringsAndQuotedNamesDoNotChange()
    {
        Assert.Equal(
            "-- the albums\nSELECT\n    \"select\",\n    'from where' /* note */\nFROM albums",
            SqlFormatter.Format("-- the albums\nselect \"select\", 'from where' /* note */ from albums"));
    }

    [Fact]
    public void TextWithoutTokensDoesNotChange()
    {
        Assert.Equal("   ", SqlFormatter.Format("   "));
    }
}