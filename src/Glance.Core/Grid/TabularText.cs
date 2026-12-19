using System.Text;

namespace Glance.Core.Grid;

/// <summary>
/// Writes cells as tab-separated text, the format that Excel and Google Sheets read from the clipboard.
/// </summary>
public static class TabularText
{
    /// <param name="columnNames">The names of all columns.</param>
    /// <param name="rows">All rows. Only the rows and columns of <paramref name="range"/> are written.</param>
    /// <param name="range">The cells to write.</param>
    /// <param name="includeColumnNames">If <see langword="true"/>, the first line has the column names.</param>
    /// <param name="format">Writes 1 value as text.</param>
    public static string Write(
        IReadOnlyList<string> columnNames,
        IReadOnlyList<IReadOnlyList<object?>> rows,
        CellRange range,
        bool includeColumnNames,
        Func<object?, string> format)
    {
        ArgumentNullException.ThrowIfNull(columnNames);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(format);

        StringBuilder text = new();
        if (includeColumnNames)
        {
            AppendLine(text, range, column => columnNames[column]);
        }

        for (int row = range.Top; row <= range.Bottom; row++)
        {
            IReadOnlyList<object?> values = rows[row];
            AppendLine(text, range, column => format(values[column]));
        }

        return text.ToString();
    }

    private static void AppendLine(StringBuilder text, CellRange range, Func<int, string> getText)
    {
        for (int column = range.Left; column <= range.Right; column++)
        {
            if (column > range.Left)
            {
                text.Append('\t');
            }

            text.Append(Quote(getText(column)));
        }

        text.Append("\r\n");
    }

    private static string Quote(string value)
    {
        // Excel puts a value with a tab, a line end or a quote in quotes, and doubles the quotes in it.
        return value.AsSpan().IndexOfAny("\t\r\n\"") >= 0 ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : value;
    }
}