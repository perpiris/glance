namespace Glance.Core.Schema;

/// <summary>
/// A foreign key of a table.
/// </summary>
/// <param name="Columns">The columns of this table, in key order.</param>
/// <param name="ReferencedTable">The table that the key refers to.</param>
/// <param name="ReferencedColumns">
/// The columns of <paramref name="ReferencedTable"/>, in key order.
/// Empty if the key refers to the primary key without naming its columns.
/// </param>
public sealed record ForeignKeyInfo(IReadOnlyList<string> Columns, string ReferencedTable, IReadOnlyList<string> ReferencedColumns);