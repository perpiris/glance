using System.Text;

namespace Glance.Core.Sql;

/// <summary>
/// Formats SQL text: keywords in upper case, each clause on a new line, and the items of SELECT, SET and VALUES on
/// their own lines. Strings, names and comments do not change.
/// </summary>
/// <example>
/// <code>
/// SELECT
///     a.Title,
///     b.Name
/// FROM albums a
/// JOIN artists b ON a.ArtistId = b.ArtistId
/// WHERE a.AlbumId > 10
///     AND b.Name LIKE 'A%'
/// ORDER BY a.Title
/// </code>
/// </example>
public static class SqlFormatter
{
    private const int IndentSize = 4;

    // A clause keyword starts a new line at the indent of its level.
    private static readonly HashSet<string> ClauseKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "FROM", "WHERE", "GROUP", "ORDER", "HAVING", "LIMIT", "OFFSET", "UNION", "EXCEPT", "INTERSECT",
        "VALUES", "SET", "UPDATE", "DELETE", "INSERT", "WITH", "RETURNING", "WINDOW",
    };

    // The words that start a join. JOIN alone starts a join too, if no other join word comes before it.
    private static readonly HashSet<string> JoinKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "LEFT", "RIGHT", "INNER", "CROSS", "FULL", "NATURAL",
    };

    // After these clauses, each item of the list is on its own line.
    private static readonly HashSet<string> ListClauses = new(StringComparer.OrdinalIgnoreCase) { "SELECT", "SET", "VALUES" };

    // In these clauses, AND and OR start a new line.
    private static readonly HashSet<string> ConditionClauses = new(StringComparer.OrdinalIgnoreCase) { "WHERE", "HAVING", "ON" };

    /// <summary>
    /// Returns the formatted text. Lines end with <c>\n</c>.
    /// </summary>
    public static string Format(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        List<SqlToken> tokens = [.. SqlTokenizer.Tokenize(sql).Where(t => t.Kind != SqlTokenKind.Whitespace)];
        return tokens.Count == 0 ? sql : new Writer(sql, tokens).Write();
    }

    /// <summary>
    /// 1 level of parentheses. The text outside all parentheses is level 0.
    /// </summary>
    private sealed class Level
    {
        public required int Indent { get; init; }

        public required bool IsSubquery { get; init; }

        /// <summary>
        /// The last clause keyword of the level, for example "SELECT" or "WHERE".
        /// </summary>
        public string Clause { get; set; } = "";
    }

    private sealed class Writer(string sql, List<SqlToken> tokens)
    {
        private readonly StringBuilder _text = new();
        private readonly Stack<Level> _levels = new([new Level { Indent = 0, IsSubquery = true }]);
        private string _previousWord = "";
        private string _lastKeyword = "";
        private int _itemsAfterKeyword;
        private bool _isBetween;
        private bool _needsSpace;

        // After SELECT, the first item goes to a new line, but DISTINCT or ALL stays on the SELECT line.
        private bool _isListStartPending;

        private Level Current => _levels.Peek();

        public string Write()
        {
            for (int i = 0; i < tokens.Count; i++)
            {
                SqlToken token = tokens[i];
                string text = sql.Substring(token.Start, token.Length);
                switch (token.Kind)
                {
                    case SqlTokenKind.Comment:
                        WriteComment(text);
                        break;
                    case SqlTokenKind.Word when SqlKeywords.IsKeyword(text):
                        WriteKeyword(text.ToUpperInvariant());
                        break;
                    case SqlTokenKind.Symbol:
                        WriteSymbol(text, i);
                        break;
                    default:
                        WriteItem(text);
                        break;
                }
            }

            return _text.ToString().TrimEnd();
        }

        private void WriteComment(string text)
        {
            WriteItem(text);
            if (text.StartsWith("--", StringComparison.Ordinal))
            {
                // A line comment ends at the end of the line, so the next token must go to a new line.
                NewLine(Current.Indent);
            }
        }

        private void WriteKeyword(string keyword)
        {
            Level level = Current;
            bool isJoinStart = JoinKeywords.Contains(keyword) || (keyword == "JOIN" && !JoinKeywords.Contains(_previousWord) && _previousWord != "OUTER");
            // DELETE FROM is 1 clause.
            bool isClause = ClauseKeywords.Contains(keyword) && !(keyword == "FROM" && _previousWord == "DELETE");

            if (isClause || isJoinStart)
            {
                _isBetween = false;
                level.Clause = isJoinStart ? "JOIN" : keyword;
                NewLine(level.Indent);
                WriteWord(keyword);
                _isListStartPending = ListClauses.Contains(keyword);
                if (keyword is "UNION" or "EXCEPT" or "INTERSECT")
                {
                    _isListStartPending = false;
                }

                return;
            }

            if (keyword == "ON")
            {
                level.Clause = "ON";
            }
            else if (keyword == "BETWEEN")
            {
                _isBetween = true;
            }
            else if (keyword is "AND" or "OR" && ConditionClauses.Contains(level.Clause))
            {
                if (keyword == "AND" && _isBetween)
                {
                    _isBetween = false;
                }
                else
                {
                    NewLine(level.Indent + IndentSize);
                }
            }

            if (_isListStartPending && keyword is not ("DISTINCT" or "ALL"))
            {
                StartListItem();
            }

            WriteWord(keyword);
        }

        private void WriteSymbol(string symbol, int index)
        {
            switch (symbol)
            {
                case "(":
                    bool isSubquery = index + 1 < tokens.Count && IsWord(tokens[index + 1], "SELECT", "WITH");
                    // A function call has no space before "(": COUNT(*). A keyword has one: IN (1, 2). So has the table of
                    // INSERT INTO t (a, b).
                    bool isTable = _lastKeyword is "INTO" or "TABLE" && _itemsAfterKeyword == 1;
                    bool isCall = _needsSpace && _previousWord.Length == 0 && !isTable;
                    StartItemIfPending();
                    Append("(", space: !isCall);
                    _levels.Push(new Level { Indent = isSubquery ? Current.Indent + IndentSize : Current.Indent, IsSubquery = isSubquery });
                    _needsSpace = false;
                    break;
                case ")":
                    Level closed = _levels.Count > 1 ? _levels.Pop() : Current;
                    if (closed.IsSubquery && _levels.Count > 0 && closed.Indent > Current.Indent)
                    {
                        NewLine(Current.Indent + (Current.Clause.Length > 0 && ListClauses.Contains(Current.Clause) ? IndentSize : 0));
                    }

                    Append(")", space: false);
                    _needsSpace = true;
                    _previousWord = "";
                    break;
                case ",":
                    Append(",", space: false);
                    if (ListClauses.Contains(Current.Clause))
                    {
                        NewLine(Current.Indent + IndentSize);
                    }
                    else
                    {
                        _needsSpace = true;
                    }

                    break;
                case ".":
                    Append(".", space: false);
                    _needsSpace = false;
                    break;
                case ";":
                    Append(";", space: false);
                    _levels.Clear();
                    _levels.Push(new Level { Indent = 0, IsSubquery = true });
                    // An empty line between 2 statements.
                    _text.Append("\n\n");
                    _needsSpace = false;
                    _isListStartPending = false;
                    break;
                default:
                    StartItemIfPending();
                    Append(symbol, space: true);
                    _needsSpace = true;
                    _previousWord = "";
                    break;
            }
        }

        private void WriteItem(string text)
        {
            StartItemIfPending();
            bool afterDot = _text.Length > 0 && _text[^1] == '.';
            Append(text, space: !afterDot);
            _needsSpace = true;
            _previousWord = "";
            _itemsAfterKeyword++;
        }

        private void WriteWord(string keyword)
        {
            Append(keyword, space: true);
            _needsSpace = true;
            _previousWord = keyword;
            _lastKeyword = keyword;
            _itemsAfterKeyword = 0;
        }

        private void StartItemIfPending()
        {
            if (_isListStartPending)
            {
                StartListItem();
            }
        }

        private void StartListItem()
        {
            _isListStartPending = false;
            NewLine(Current.Indent + IndentSize);
        }

        private void Append(string text, bool space)
        {
            bool atLineStart = _text.Length == 0 || (_text[^1] is '\n' or ' ' && IsIndentOnly());
            if (space && _needsSpace && !atLineStart)
            {
                _text.Append(' ');
            }

            _text.Append(text);
        }

        /// <summary>
        /// <see langword="true"/> if the current line has only spaces, so the next text needs no space before it.
        /// </summary>
        private bool IsIndentOnly()
        {
            for (int i = _text.Length - 1; i >= 0; i--)
            {
                if (_text[i] == '\n')
                {
                    return true;
                }

                if (_text[i] != ' ')
                {
                    return false;
                }
            }

            return true;
        }

        private void NewLine(int indent)
        {
            // Remove the spaces at the end of the current line. An empty text needs no new line.
            while (_text.Length > 0 && _text[^1] == ' ')
            {
                _text.Length--;
            }

            if (_text.Length > 0 && _text[^1] != '\n')
            {
                _text.Append('\n');
            }

            if (_text.Length > 0)
            {
                _text.Append(' ', indent);
            }

            _needsSpace = false;
        }

        private bool IsWord(SqlToken token, params string[] words)
        {
            return token.Kind == SqlTokenKind.Word && words.Contains(sql.Substring(token.Start, token.Length), StringComparer.OrdinalIgnoreCase);
        }
    }
}