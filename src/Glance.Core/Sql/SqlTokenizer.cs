namespace Glance.Core.Sql;

/// <summary>
/// Splits SQL text into tokens, so that the editor can tell code from comments, strings and quoted names.
/// </summary>
/// <remarks>
/// The tokenizer accepts any text. A string, a quoted name or a block comment without an end goes to the end of the text.
/// The tokens cover all of the text, without gaps.
/// </remarks>
public static class SqlTokenizer
{
    public static IEnumerable<SqlToken> Tokenize(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        return TokenizeIterator(sql);
    }

    private static IEnumerable<SqlToken> TokenizeIterator(string sql)
    {
        int position = 0;
        while (position < sql.Length)
        {
            (SqlTokenKind kind, int end) = ReadToken(sql, position);
            yield return new SqlToken(kind, position, end - position);
            position = end;
        }
    }

    private static (SqlTokenKind Kind, int End) ReadToken(string sql, int start)
    {
        char c = sql[start];
        char next = start + 1 < sql.Length ? sql[start + 1] : '\0';
        return c switch
        {
            _ when char.IsWhiteSpace(c) => (SqlTokenKind.Whitespace, Skip(sql, start, char.IsWhiteSpace)),
            '-' when next == '-' => (SqlTokenKind.Comment, EndOfLine(sql, start)),
            '/' when next == '*' => (SqlTokenKind.Comment, EndOf(sql, start + 2, "*/")),
            '\'' => (SqlTokenKind.StringLiteral, EndOfQuoted(sql, start, '\'')),
            '"' or '`' => (SqlTokenKind.QuotedIdentifier, EndOfQuoted(sql, start, c)),
            '[' => (SqlTokenKind.QuotedIdentifier, EndOf(sql, start + 1, "]")),
            _ when char.IsAsciiDigit(c) || (c == '.' && char.IsAsciiDigit(next)) => (SqlTokenKind.Number, EndOfNumber(sql, start)),
            _ when IsWordStart(c) => (SqlTokenKind.Word, Skip(sql, start, IsWordPart)),
            _ => (SqlTokenKind.Symbol, start + 1),
        };
    }

    private static bool IsWordStart(char c)
    {
        return char.IsLetter(c) || c == '_';
    }

    private static bool IsWordPart(char c)
    {
        // SQLite also accepts $ after the first character of a name.
        return char.IsLetterOrDigit(c) || c is '_' or '$';
    }

    private static int Skip(string sql, int start, Func<char, bool> isPart)
    {
        int end = start;
        while (end < sql.Length && isPart(sql[end]))
        {
            end++;
        }

        return end;
    }

    private static int EndOfLine(string sql, int start)
    {
        // The editor ends a line with \r only, so both characters end a line comment.
        int length = sql.AsSpan(start).IndexOfAny('\r', '\n');
        return length < 0 ? sql.Length : start + length;
    }

    private static int EndOf(string sql, int searchStart, string terminator)
    {
        int end = sql.IndexOf(terminator, searchStart, StringComparison.Ordinal);
        return end < 0 ? sql.Length : end + terminator.Length;
    }

    private static int EndOfQuoted(string sql, int start, char quote)
    {
        // 2 quotes in a row are 1 quote in the value, so the quoted part goes on.
        int end = start + 1;
        while (end < sql.Length)
        {
            if (sql[end] == quote)
            {
                if (end + 1 < sql.Length && sql[end + 1] == quote)
                {
                    end += 2;
                    continue;
                }

                return end + 1;
            }

            end++;
        }

        return sql.Length;
    }

    private static int EndOfNumber(string sql, int start)
    {
        if (sql[start] == '0' && start + 1 < sql.Length && sql[start + 1] is 'x' or 'X')
        {
            return Skip(sql, start + 2, char.IsAsciiHexDigit);
        }

        int end = Skip(sql, start, char.IsAsciiDigit);
        if (end < sql.Length && sql[end] == '.')
        {
            end = Skip(sql, end + 1, char.IsAsciiDigit);
        }

        // An exponent counts only if a digit follows, so "1e" is a number and a word.
        if (end < sql.Length && sql[end] is 'e' or 'E')
        {
            int digits = end + 1 < sql.Length && sql[end + 1] is '+' or '-' ? end + 2 : end + 1;
            if (digits < sql.Length && char.IsAsciiDigit(sql[digits]))
            {
                end = Skip(sql, digits, char.IsAsciiDigit);
            }
        }

        return end;
    }
}