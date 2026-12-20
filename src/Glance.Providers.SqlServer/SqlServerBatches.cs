using System.Globalization;
using System.Text.RegularExpressions;

namespace Glance.Providers.SqlServer;

/// <summary>
/// Splits a script into batches on <c>GO</c> lines, as SSMS and sqlcmd do. <c>GO</c> is not T-SQL: the client
/// splits the script and sends each batch alone.
/// </summary>
internal static partial class SqlServerBatches
{
    /// <summary>
    /// Splits the script. A <c>GO</c> line has only <c>GO</c> on it, in any case, with an optional count and an optional
    /// <c>--</c> comment. <c>GO 3</c> runs the batch before it 3 times. A <c>GO</c> in a string, a quoted name or a
    /// comment does not split.
    /// </summary>
    public static IReadOnlyList<string> Split(string sql)
    {
        List<string> batches = [];
        int batchStart = 0;
        int position = 0;
        bool isLineStart = true;
        while (position < sql.Length)
        {
            if (isLineStart && TryReadGoLine(sql, position, out int lineEnd, out int count))
            {
                AddBatch(batches, sql[batchStart..position], count);
                position = lineEnd;
                batchStart = lineEnd;
                continue;
            }

            char current = sql[position];
            isLineStart = current == '\n';
            position = current switch
            {
                '\'' or '"' or '[' => SkipQuoted(sql, position, current == '[' ? ']' : current),
                '-' when Next(sql, position) == '-' => SkipLineComment(sql, position),
                '/' when Next(sql, position) == '*' => SkipBlockComment(sql, position),
                _ => position + 1,
            };
        }

        AddBatch(batches, sql[batchStart..], 1);
        return batches;
    }

    [GeneratedRegex(@"\A[ \t]*GO(?:[ \t]+(?<count>[0-9]{1,9}))?[ \t]*(?:--[^\n]*)?\r?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GoLine();

    // lineEnd is the position after the '\n' of the line, or the end of the text.
    private static bool TryReadGoLine(string sql, int lineStart, out int lineEnd, out int count)
    {
        int newLine = sql.IndexOf('\n', lineStart);
        lineEnd = newLine < 0 ? sql.Length : newLine + 1;
        Match match = GoLine().Match(sql[lineStart..(newLine < 0 ? sql.Length : newLine)]);
        count = match.Groups["count"].Success ? int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture) : 1;
        return match.Success;
    }

    private static char Next(string sql, int position)
    {
        return position + 1 < sql.Length ? sql[position + 1] : '\0';
    }

    // In a string or a quoted name, 2 closing characters are 1 character of the text: 'it''s', [a]]b].
    private static int SkipQuoted(string sql, int start, char close)
    {
        int position = start + 1;
        while (position < sql.Length)
        {
            if (sql[position] == close)
            {
                if (Next(sql, position) != close)
                {
                    return position + 1;
                }

                position++;
            }

            position++;
        }

        return sql.Length;
    }

    // Stops at the '\n', so the next line can be a GO line.
    private static int SkipLineComment(string sql, int start)
    {
        int newLine = sql.IndexOf('\n', start);
        return newLine < 0 ? sql.Length : newLine;
    }

    // Block comments can be nested in T-SQL: /* a /* b */ c */.
    private static int SkipBlockComment(string sql, int start)
    {
        int depth = 0;
        int position = start;
        while (position < sql.Length)
        {
            if (sql[position] == '/' && Next(sql, position) == '*')
            {
                depth++;
                position += 2;
            }
            else if (sql[position] == '*' && Next(sql, position) == '/')
            {
                depth--;
                position += 2;
                if (depth == 0)
                {
                    return position;
                }
            }
            else
            {
                position++;
            }
        }

        return sql.Length;
    }

    private static void AddBatch(List<string> batches, string text, int count)
    {
        string trimmed = text.Trim();
        if (trimmed.Length > 0 && trimmed != ";")
        {
            for (int i = 0; i < count; i++)
            {
                batches.Add(trimmed);
            }
        }
    }
}