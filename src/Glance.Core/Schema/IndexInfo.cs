namespace Glance.Core.Schema;

/// <summary>
/// An index of a table.
/// </summary>
/// <param name="Name">The index name. SQLite creates names that start with <c>sqlite_autoindex_</c> for keys and <c>UNIQUE</c>.</param>
/// <param name="IsUnique">If <see langword="true"/>, the index refuses duplicate values.</param>
/// <param name="Columns">The indexed columns, in index order. An expression shows as <c>(expression)</c>.</param>
public sealed record IndexInfo(string Name, bool IsUnique, IReadOnlyList<string> Columns);