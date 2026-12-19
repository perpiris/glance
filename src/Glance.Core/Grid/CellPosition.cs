namespace Glance.Core.Grid;

/// <summary>
/// A cell of a results grid, as 0-based row and column indexes.
/// </summary>
public readonly record struct CellPosition(int Row, int Column);