namespace Glance.Core.Query;

/// <summary>
/// A column of a result set.
/// </summary>
/// <param name="Name">The column name.</param>
/// <param name="DataTypeName">The type name that the database reports, for example "INTEGER".</param>
public sealed record ResultColumn(string Name, string DataTypeName);