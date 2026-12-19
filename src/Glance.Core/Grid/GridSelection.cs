namespace Glance.Core.Grid;

/// <summary>
/// The selection of a results grid: 1 rectangle from an anchor cell to the current cell, as in SSMS.
/// </summary>
/// <remarks>
/// A plain click sets both cells. Shift moves only the current cell, so the rectangle grows from the anchor.
/// All moves stay inside the grid, so a large step, for example <see cref="int.MaxValue"/>, goes to the edge.
/// </remarks>
public sealed class GridSelection
{
    /// <summary>
    /// The cell that has the keyboard focus, or <see langword="null"/> if nothing is selected.
    /// </summary>
    public CellPosition? Current { get; private set; }

    /// <summary>
    /// The fixed corner of the rectangle, or <see langword="null"/> if nothing is selected.
    /// </summary>
    public CellPosition? Anchor { get; private set; }

    /// <summary>
    /// The selected rectangle, or <see langword="null"/> if nothing is selected.
    /// </summary>
    public CellRange? Range => Anchor is { } anchor && Current is { } current
        ? new CellRange(
            Math.Min(anchor.Row, current.Row),
            Math.Min(anchor.Column, current.Column),
            Math.Max(anchor.Row, current.Row),
            Math.Max(anchor.Column, current.Column))
        : null;

    public void Clear()
    {
        Anchor = null;
        Current = null;
    }

    /// <summary>
    /// Selects 1 cell, or with <paramref name="extend"/> the rectangle from the anchor to the cell.
    /// </summary>
    public void Select(CellPosition cell, bool extend)
    {
        Current = cell;
        if (!extend || Anchor is null)
        {
            Anchor = cell;
        }
    }

    /// <summary>
    /// Selects a whole row, or with <paramref name="extend"/> all rows from the anchor row to this row.
    /// </summary>
    public void SelectRow(int row, bool extend, int columnCount)
    {
        int anchorRow = extend && Anchor is { } anchor ? anchor.Row : row;
        Anchor = new CellPosition(anchorRow, 0);
        Current = new CellPosition(row, columnCount - 1);
    }

    public void SelectAll(int rowCount, int columnCount)
    {
        if (rowCount == 0 || columnCount == 0)
        {
            Clear();
            return;
        }

        Anchor = new CellPosition(0, 0);
        Current = new CellPosition(rowCount - 1, columnCount - 1);
    }

    /// <summary>
    /// Moves the current cell. Without a current cell, the move starts at the first cell.
    /// </summary>
    public void Move(int rows, int columns, bool extend, int rowCount, int columnCount)
    {
        if (rowCount == 0 || columnCount == 0)
        {
            return;
        }

        CellPosition from = Current ?? new CellPosition(0, 0);
        Select(new CellPosition(Clamp(from.Row, rows, rowCount), Clamp(from.Column, columns, columnCount)), extend);
    }

    private static int Clamp(int start, int step, int count)
    {
        // A long addition, so a step of int.MaxValue does not overflow.
        return (int)Math.Clamp((long)start + step, 0, count - 1);
    }
}