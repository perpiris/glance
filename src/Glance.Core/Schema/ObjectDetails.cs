namespace Glance.Core.Schema;

/// <summary>
/// The parts of a table or a view. A view has columns only.
/// </summary>
/// <param name="Columns">The columns, in table order.</param>
/// <param name="ForeignKeys">The foreign keys.</param>
/// <param name="Indexes">The indexes, sorted by name.</param>
/// <param name="Triggers">The names of the triggers, sorted by name.</param>
public sealed record ObjectDetails(
    IReadOnlyList<ColumnInfo> Columns,
    IReadOnlyList<ForeignKeyInfo> ForeignKeys,
    IReadOnlyList<IndexInfo> Indexes,
    IReadOnlyList<string> Triggers);