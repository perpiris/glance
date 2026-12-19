using Glance.Core.Grid;

using Xunit;

namespace Glance.Core.Tests.Grid;

public class GridSelectionTests
{
    private const int Rows = 10;
    private const int Columns = 4;

    private readonly GridSelection _selection = new();

    [Fact]
    public void AClickSelectsOneCell()
    {
        _selection.Select(new CellPosition(2, 1), extend: false);

        Assert.Equal(new CellRange(2, 1, 2, 1), _selection.Range);
    }

    [Fact]
    public void AShiftClickSelectsTheRectangleFromTheAnchorInAnyDirection()
    {
        _selection.Select(new CellPosition(5, 3), extend: false);
        _selection.Select(new CellPosition(2, 1), extend: true);

        Assert.Equal(new CellRange(2, 1, 5, 3), _selection.Range);
        Assert.Equal(new CellPosition(2, 1), _selection.Current);
    }

    [Fact]
    public void MoveStartsAtTheFirstCellAndStaysInsideTheGrid()
    {
        _selection.Move(-1, -1, extend: false, Rows, Columns);
        Assert.Equal(new CellPosition(0, 0), _selection.Current);

        _selection.Move(int.MaxValue, int.MaxValue, extend: false, Rows, Columns);
        Assert.Equal(new CellPosition(Rows - 1, Columns - 1), _selection.Current);
        Assert.Equal(_selection.Current, _selection.Anchor);
    }

    [Fact]
    public void AShiftMoveKeepsTheAnchor()
    {
        _selection.Select(new CellPosition(3, 1), extend: false);
        _selection.Move(2, 1, extend: true, Rows, Columns);

        Assert.Equal(new CellRange(3, 1, 5, 2), _selection.Range);
    }

    [Fact]
    public void SelectRowSelectsAllColumnsAndExtendsFromTheAnchorRow()
    {
        _selection.Select(new CellPosition(4, 2), extend: false);
        _selection.SelectRow(7, extend: true, Columns);

        Assert.Equal(new CellRange(4, 0, 7, Columns - 1), _selection.Range);
    }

    [Fact]
    public void SelectAllSelectsEveryCellAndClearsAnEmptyGrid()
    {
        _selection.SelectAll(Rows, Columns);
        Assert.Equal(new CellRange(0, 0, Rows - 1, Columns - 1), _selection.Range);

        _selection.SelectAll(0, Columns);
        Assert.Null(_selection.Range);
    }

    [Fact]
    public void MoveDoesNothingInAnEmptyGrid()
    {
        _selection.Move(1, 1, extend: false, 0, Columns);

        Assert.Null(_selection.Current);
    }
}