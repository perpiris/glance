using Glance.Core.Schema;
using Glance.Core.Sql;

namespace Glance.Core.Editor;

public enum CompletionKind
{
    Keyword,
    Table,
    View,
    Column,
}

/// <summary>
/// 1 suggestion of the autocomplete list.
/// </summary>
/// <param name="Text">The name or keyword that the list shows.</param>
/// <param name="Kind">The kind, for the icon.</param>
/// <param name="Detail">More text, for example the tables of a column.</param>
/// <param name="InsertText">The text to insert. A name that is not a plain identifier gets quotes.</param>
public sealed record CompletionItem(string Text, CompletionKind Kind, string Detail, string InsertText);

/// <summary>
/// The suggestions for the word at the cursor.
/// </summary>
/// <param name="Start">The start of the word. The selected item replaces the text from here to the cursor.</param>
/// <param name="Items">The suggestions, best first.</param>
public sealed record CompletionResult(int Start, IReadOnlyList<CompletionItem> Items);

/// <summary>
/// Suggests keywords, tables, views and columns for the word at the cursor of a SQL text.
/// </summary>
/// <remarks>
/// After <c>name.</c> it suggests only the columns of that table. The name can be a table or an alias from
/// <c>FROM</c> or <c>JOIN</c>. In other places the columns of the tables in the text come first.
/// </remarks>
public sealed class SqlCompletion
{
    /// <summary>
    /// The most items in 1 result, so the list stays short.
    /// </summary>
    public const int MaxItems = 50;

    // After these keywords, a table name is the most likely word.
    private static readonly HashSet<string> TableKeywords = new(StringComparer.OrdinalIgnoreCase) { "FROM", "JOIN", "INTO", "UPDATE", "TABLE" };

    private readonly IReadOnlyList<SchemaObject> _objects;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<ColumnInfo>> _columns;

    /// <param name="objects">The tables and views of the database.</param>
    /// <param name="columns">The columns of each table and view, by name. The compare must ignore case.</param>
    public SqlCompletion(IReadOnlyList<SchemaObject> objects, IReadOnlyDictionary<string, IReadOnlyList<ColumnInfo>> columns)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(columns);
        _objects = objects;
        _columns = columns;
    }

    /// <summary>
    /// Returns the suggestions for the word before <paramref name="caret"/>, or <see langword="null"/> if there are none.
    /// </summary>
    /// <param name="text">The SQL text.</param>
    /// <param name="caret">The position of the cursor in the text.</param>
    /// <param name="explicitly">
    /// <see langword="true"/> if the user asked for the list (Ctrl+Space). Then an empty word gets suggestions too.
    /// </param>
    public CompletionResult? Complete(string text, int caret, bool explicitly)
    {
        ArgumentNullException.ThrowIfNull(text);
        caret = Math.Clamp(caret, 0, text.Length);
        List<SqlToken> tokens = [.. SqlTokenizer.Tokenize(text)];
        if (IsInCommentOrString(tokens, text, caret))
        {
            return null;
        }

        int start = caret;
        while (start > 0 && IsWordChar(text[start - 1]))
        {
            start--;
        }

        string prefix = text[start..caret];
        string? qualifier = start > 0 && text[start - 1] == '.' ? ReadQualifier(text, start - 1) : null;
        if (prefix.Length == 0 && qualifier is null && !explicitly)
        {
            return null;
        }

        List<CompletionItem> items = qualifier is null
            ? SuggestWords(text, tokens, start, prefix)
            : SuggestColumns(ResolveTable(tokens, text, qualifier), prefix);
        return items.Count == 0 ? null : new CompletionResult(start, items);
    }

    private static bool IsWordChar(char c)
    {
        return char.IsLetterOrDigit(c) || c == '_';
    }

    private static bool IsInCommentOrString(IReadOnlyList<SqlToken> tokens, string text, int caret)
    {
        // A token that ends at the cursor counts, except a closed string: after 'abc' the cursor is outside.
        foreach (SqlToken token in tokens)
        {
            int end = token.Start + token.Length;
            if (token.Start < caret && caret <= end)
            {
                bool isClosed = token.Length >= 2 && text[end - 1] == text[token.Start];
                return token.Kind == SqlTokenKind.Comment
                    || (token.Kind is SqlTokenKind.StringLiteral or SqlTokenKind.QuotedIdentifier && (caret < end || !isClosed));
            }
        }

        return false;
    }

    /// <summary>
    /// Reads the name before the dot at <paramref name="dot"/>: a plain word, or a name in "", [] or ``.
    /// </summary>
    private static string? ReadQualifier(string text, int dot)
    {
        int end = dot;
        if (end > 0 && text[end - 1] is '"' or ']' or '`')
        {
            char close = text[end - 1];
            char open = close == ']' ? '[' : close;
            int openIndex = text.LastIndexOf(open, end - 2);
            return openIndex < 0 ? null : text[(openIndex + 1)..(end - 1)];
        }

        int start = end;
        while (start > 0 && IsWordChar(text[start - 1]))
        {
            start--;
        }

        return start == end ? null : text[start..end];
    }

    private static string Unquote(string word)
    {
        return word.Length >= 2 && word[0] is '"' or '[' or '`' ? word[1..^1] : word;
    }

    private static string Quote(string name)
    {
        bool isPlain = name.Length > 0 && !char.IsDigit(name[0]) && name.All(IsWordChar) && !SqlKeywords.IsKeyword(name);
        return isPlain ? name : $"\"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    /// <summary>
    /// Finds the names after FROM and JOIN, with their aliases: "FROM albums a" gives albums → albums and a → albums.
    /// </summary>
    private static Dictionary<string, string> FindTableNames(IReadOnlyList<SqlToken> tokens, string text)
    {
        List<string> words = [.. tokens
            .Where(t => t.Kind is SqlTokenKind.Word or SqlTokenKind.QuotedIdentifier or SqlTokenKind.Symbol)
            .Select(t => text.Substring(t.Start, t.Length))];
        Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i + 1 < words.Count; i++)
        {
            if (!words[i].Equals("FROM", StringComparison.OrdinalIgnoreCase) && !words[i].Equals("JOIN", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string table = Unquote(words[i + 1]);
            names.TryAdd(table, table);
            int next = i + 2;
            if (next < words.Count && words[next].Equals("AS", StringComparison.OrdinalIgnoreCase))
            {
                next++;
            }

            if (next < words.Count && words[next].All(IsWordChar) && !SqlKeywords.IsKeyword(words[next]))
            {
                names.TryAdd(words[next], table);
            }
        }

        return names;
    }

    private static bool Matches(string name, string prefix)
    {
        return name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private string? ResolveTable(IReadOnlyList<SqlToken> tokens, string text, string qualifier)
    {
        return FindTableNames(tokens, text).TryGetValue(qualifier, out string? table) ? table
            : _columns.ContainsKey(qualifier) ? qualifier
            : null;
    }

    private List<CompletionItem> SuggestColumns(string? table, string prefix)
    {
        return table is null || !_columns.TryGetValue(table, out IReadOnlyList<ColumnInfo>? columns)
            ? []
            : [.. columns
            .Where(c => Matches(c.Name, prefix))
            .Select(c => new CompletionItem(c.Name, CompletionKind.Column, c.DataType, Quote(c.Name)))
            .Take(MaxItems)];
    }

    private List<CompletionItem> SuggestWords(string text, IReadOnlyList<SqlToken> tokens, int start, string prefix)
    {
        HashSet<string> tablesInText = [.. FindTableNames(tokens, text).Values];
        SqlToken[] wordsBefore = [.. tokens.Where(t => t.Start + t.Length <= start && t.Kind == SqlTokenKind.Word)];
        bool expectsTable = wordsBefore.Length > 0 && TableKeywords.Contains(text.Substring(wordsBefore[^1].Start, wordsBefore[^1].Length));

        List<(int Rank, CompletionItem Item)> ranked = [];
        foreach (SchemaObject schemaObject in _objects.Where(o => Matches(o.Name, prefix)))
        {
            CompletionKind kind = schemaObject.Kind == SchemaObjectKind.View ? CompletionKind.View : CompletionKind.Table;
            ranked.Add((expectsTable ? 0 : 2, new CompletionItem(schemaObject.Name, kind, kind.ToString().ToLowerInvariant(), Quote(schemaObject.Name))));
        }

        // 1 item for each column name, with the tables that have it.
        foreach (IGrouping<string, (string Table, ColumnInfo Column)> group in _columns
            .SelectMany(pair => pair.Value.Select(column => (Table: pair.Key, Column: column)))
            .Where(c => Matches(c.Column.Name, prefix))
            .GroupBy(c => c.Column.Name, StringComparer.OrdinalIgnoreCase))
        {
            List<string> tables = [.. group.Select(c => c.Table).Order(StringComparer.OrdinalIgnoreCase)];
            int rank = tables.Any(tablesInText.Contains) ? 1 : 4;
            ranked.Add((rank, new CompletionItem(group.Key, CompletionKind.Column, string.Join(", ", tables), Quote(group.Key))));
        }

        foreach (string keyword in SqlKeywords.All.Where(k => Matches(k, prefix)))
        {
            ranked.Add((3, new CompletionItem(keyword, CompletionKind.Keyword, "keyword", keyword)));
        }

        // A suggestion that is the same as the word adds nothing.
        return [.. ranked
            .Where(r => !r.Item.Text.Equals(prefix, StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.Rank)
            .ThenBy(r => r.Item.Text, StringComparer.OrdinalIgnoreCase)
            .Select(r => r.Item)
            .Take(MaxItems)];
    }
}