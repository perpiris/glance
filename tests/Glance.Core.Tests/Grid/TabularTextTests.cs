using Glance.Core.Grid;

using Xunit;

namespace Glance.Core.Tests.Grid;

public class TabularTextTests
{
    private static readonly string[] ColumnNames = ["id", "name", "note"];

    private static readonly IReadOnlyList<object?>[] Rows =
    [
        [1L, "a", null],
        [2L, "b\tc", "say \"hi\""],
        [3L, "line\nend", "x"],
    ];

    [Fact]
    public void WritesOnlyTheRangeWithTabsAndCrLf()
    {
        string text = TabularText.Write(ColumnNames, Rows, new CellRange(0, 0, 0, 1), includeColumnNames: false, Format);

        Assert.Equal("1\ta\r\n", text);
    }

    [Fact]
    public void WritesTheColumnNamesFirst()
    {
        string text = TabularText.Write(ColumnNames, Rows, new CellRange(0, 1, 0, 2), includeColumnNames: true, Format);

        Assert.Equal("name\tnote\r\na\t\r\n", text);
    }

    [Fact]
    public void QuotesValuesWithTabsLineEndsAndQuotes()
    {
        string text = TabularText.Write(ColumnNames, Rows, new CellRange(1, 1, 2, 2), includeColumnNames: false, Format);

        Assert.Equal("\"b\tc\"\t\"say \"\"hi\"\"\"\r\n\"line\nend\"\tx\r\n", text);
    }

    private static string Format(object? value)
    {
        return value?.ToString() ?? "";
    }
}