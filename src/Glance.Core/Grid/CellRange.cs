namespace Glance.Core.Grid;

/// <summary>
/// A rectangle of cells. All 4 bounds are included.
/// </summary>
public readonly record struct CellRange(int Top, int Left, int Bottom, int Right)
{
    public bool Contains(int row, int column)
    {
        return row >= Top && row <= Bottom && column >= Left && column <= Right;
    }
}