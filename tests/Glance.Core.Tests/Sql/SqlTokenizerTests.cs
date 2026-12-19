using Glance.Core.Sql;

using Xunit;

namespace Glance.Core.Tests.Sql;

public class SqlTokenizerTests
{
    public static TheoryData<string, SqlTokenKind> SingleTokens => new()
    {
        { "-- note", SqlTokenKind.Comment },
        { "/* a\n b */", SqlTokenKind.Comment },
        { "/* no end", SqlTokenKind.Comment },
        { "'it''s'", SqlTokenKind.StringLiteral },
        { "'no end", SqlTokenKind.StringLiteral },
        { "\"my \"\"name\"\"\"", SqlTokenKind.QuotedIdentifier },
        { "[my name]", SqlTokenKind.QuotedIdentifier },
        { "`my name`", SqlTokenKind.QuotedIdentifier },
        { "42", SqlTokenKind.Number },
        { "3.14", SqlTokenKind.Number },
        { ".5", SqlTokenKind.Number },
        { "1e-3", SqlTokenKind.Number },
        { "0x1F", SqlTokenKind.Number },
        { "Track_Id", SqlTokenKind.Word },
        { "Größe", SqlTokenKind.Word },
    };

    [Theory]
    [MemberData(nameof(SingleTokens))]
    public void ReadsTheWholeTextAsOneToken(string sql, SqlTokenKind kind)
    {
        SqlToken token = Assert.Single(SqlTokenizer.Tokenize(sql));

        Assert.Equal(new SqlToken(kind, 0, sql.Length), token);
    }

    [Fact]
    public void SplitsAStatementIntoTokensWithoutGaps()
    {
        const string sql = "SELECT a, 'x' -- c\nFROM [t];";

        string[] parts = [.. SqlTokenizer.Tokenize(sql).Select(t => $"{t.Kind}:{sql.Substring(t.Start, t.Length)}")];

        Assert.Equal(
            [
                "Word:SELECT", "Whitespace: ", "Word:a", "Symbol:,", "Whitespace: ", "StringLiteral:'x'", "Whitespace: ",
                "Comment:-- c", "Whitespace:\n", "Word:FROM", "Whitespace: ", "QuotedIdentifier:[t]", "Symbol:;",
            ],
            parts);
    }

    [Theory]
    [InlineData("-- a\rb")]
    [InlineData("-- a\nb")]
    [InlineData("-- a\r\nb")]
    public void EndsALineCommentAtAnyLineEnd(string sql)
    {
        SqlToken[] tokens = [.. SqlTokenizer.Tokenize(sql)];

        Assert.Equal(new SqlToken(SqlTokenKind.Comment, 0, 4), tokens[0]);
        Assert.Equal(SqlTokenKind.Word, tokens[^1].Kind);
    }

    [Fact]
    public void ReadsAMinusThatIsNotACommentAsASymbol()
    {
        SqlToken[] tokens = [.. SqlTokenizer.Tokenize("1-2")];

        Assert.Equal([SqlTokenKind.Number, SqlTokenKind.Symbol, SqlTokenKind.Number], tokens.Select(t => t.Kind));
    }
}