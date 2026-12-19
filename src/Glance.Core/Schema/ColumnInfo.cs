namespace Glance.Core.Schema;

/// <summary>
/// A column of a table or a view.
/// </summary>
/// <param name="Name">The column name.</param>
/// <param name="DataType">The declared type, for example <c>NVARCHAR(160)</c>. Can be empty in SQLite.</param>
/// <param name="IsNullable">If <see langword="false"/>, the column has a <c>NOT NULL</c> constraint.</param>
/// <param name="PrimaryKeyOrdinal">The 1-based position of the column in the primary key, or 0 if it is not part of it.</param>
public sealed record ColumnInfo(string Name, string DataType, bool IsNullable, int PrimaryKeyOrdinal);