namespace Glance.Core.Schema;

/// <summary>
/// The parts of a table or a view. In SQLite, a view has columns only. In SQL Server, a view can also have indexes and triggers.
/// </summary>
/// <param name="Columns">The columns, in table order.</param>
/// <param name="ForeignKeys">The foreign keys.</param>
/// <param name="Indexes">The indexes, sorted by name.</param>
/// <param name="Triggers">The names of the triggers, sorted by name.</param>
public sealed record ObjectDetails(
    IReadOnlyList<ColumnInfo> Columns,
    IReadOnlyList<ForeignKeyInfo> ForeignKeys,
    IReadOnlyList<IndexInfo> Indexes,
    IReadOnlyList<string> Triggers)
{
    /// <summary>
    /// Returns what the foreign keys of a column refer to, for example <c>artists.ArtistId</c>.
    /// Only the table name if the key does not name the referenced columns.
    /// </summary>
    /// <remarks>Names are compared without case, as SQLite and SQL Server do by default.</remarks>
    public IReadOnlyList<string> GetReferences(string column)
    {
        List<string> references = [];
        foreach (ForeignKeyInfo foreignKey in ForeignKeys)
        {
            for (int i = 0; i < foreignKey.Columns.Count; i++)
            {
                if (string.Equals(foreignKey.Columns[i], column, StringComparison.OrdinalIgnoreCase))
                {
                    references.Add(i < foreignKey.ReferencedColumns.Count
                        ? $"{foreignKey.ReferencedTable}.{foreignKey.ReferencedColumns[i]}"
                        : foreignKey.ReferencedTable);
                }
            }
        }

        return references;
    }
}