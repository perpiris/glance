namespace Glance.Core.Sql;

/// <summary>
/// A part of SQL text, as a position and a length in that text.
/// </summary>
public readonly record struct SqlToken(SqlTokenKind Kind, int Start, int Length);