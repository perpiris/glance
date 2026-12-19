using Glance.Core.Editor;
using Glance.Core.Schema;

using Xunit;

namespace Glance.Core.Tests.Editor;

public sealed class SqlCompletionTests
{
    private static readonly SqlCompletion Completion = new(
        [new SchemaObject("albums", SchemaObjectKind.Table), new SchemaObject("artists", SchemaObjectKind.Table), new SchemaObject("album list", SchemaObjectKind.View)],
        new Dictionary<string, IReadOnlyList<ColumnInfo>>(StringComparer.OrdinalIgnoreCase)
        {
            ["albums"] = [new ColumnInfo("AlbumId", "INTEGER", false, 1), new ColumnInfo("Title", "NVARCHAR", false, 0), new ColumnInfo("ArtistId", "INTEGER", false, 0)],
            ["artists"] = [new ColumnInfo("ArtistId", "INTEGER", false, 1), new ColumnInfo("Name", "NVARCHAR", true, 0)],
        });

    [Fact]
    public void AfterFromTablesComeFirstAndTheWordStartIsReturned()
    {
        CompletionResult? result = Completion.Complete("SELECT * FROM al", 16, explicitly: false);

        Assert.NotNull(result);
        Assert.Equal(14, result.Start);
        Assert.Equal(["album list", "albums"], result.Items.Take(2).Select(i => i.Text).Order(StringComparer.Ordinal));
        Assert.Equal("\"album list\"", result.Items.Single(i => i.Text == "album list").InsertText);
    }

    [Fact]
    public void AnAliasGivesOnlyTheColumnsOfItsTable()
    {
        const string sql = "SELECT a. FROM albums AS a";

        CompletionResult? result = Completion.Complete(sql, 9, explicitly: false);

        Assert.NotNull(result);
        Assert.Equal(9, result.Start);
        Assert.Equal(["AlbumId", "Title", "ArtistId"], result.Items.Select(i => i.Text));
    }

    [Fact]
    public void ATableNameBeforeTheDotWorksWithoutFrom()
    {
        CompletionResult? result = Completion.Complete("artists.Na", 10, explicitly: false);

        Assert.NotNull(result);
        Assert.Equal(["Name"], result.Items.Select(i => i.Text));
    }

    [Fact]
    public void ColumnsOfTheTablesInTheTextComeBeforeKeywords()
    {
        const string sql = "SELECT ti FROM albums";

        CompletionResult? result = Completion.Complete(sql, 9, explicitly: false);

        Assert.NotNull(result);
        Assert.Equal("Title", result.Items[0].Text);
        Assert.Contains(result.Items, i => i is { Text: "TIES", Kind: CompletionKind.Keyword });
    }

    [Fact]
    public void AColumnInSeveralTablesIsShownOnceWithItsTables()
    {
        CompletionResult? result = Completion.Complete("SELECT artisti", 14, explicitly: false);

        Assert.NotNull(result);
        CompletionItem item = Assert.Single(result.Items, i => i.Kind == CompletionKind.Column);
        Assert.Equal("albums, artists", item.Detail);
    }

    [Theory]
    [InlineData("SELECT 'al", 10)]
    [InlineData("-- al", 5)]
    [InlineData("SELECT ", 7)]
    public void NoSuggestionsInAStringInACommentOrWithoutAWord(string sql, int caret)
    {
        Assert.Null(Completion.Complete(sql, caret, explicitly: false));
    }

    [Fact]
    public void CtrlSpaceWithoutAWordShowsSuggestions()
    {
        CompletionResult? result = Completion.Complete("SELECT * FROM ", 14, explicitly: true);

        Assert.NotNull(result);
        Assert.Contains(result.Items[0].Kind, (CompletionKind[])[CompletionKind.Table, CompletionKind.View]);
        Assert.True(result.Items.Count <= SqlCompletion.MaxItems);
    }
}