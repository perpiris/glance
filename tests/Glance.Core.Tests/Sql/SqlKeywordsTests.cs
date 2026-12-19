using Glance.Core.Sql;

using Xunit;

namespace Glance.Core.Tests.Sql;

public class SqlKeywordsTests
{
    [Theory]
    [InlineData("SELECT", true)]
    [InlineData("select", true)]
    [InlineData("Current_Timestamp", true)]
    [InlineData("tracks", false)]
    [InlineData("SELECTED", false)]
    [InlineData("", false)]
    public void FindsKeywordsInAnyCase(string word, bool isKeyword)
    {
        Assert.Equal(isKeyword, SqlKeywords.IsKeyword(word));
    }
}