using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Glance.App.Controls;

/// <summary>
/// A thin area at the right edge of a column header or a pane. Drag it to change the width of the column or the pane.
/// With <see cref="ResizesRows"/>, it is a horizontal bar between 2 rows, and a drag changes the height of a row.
/// </summary>
/// <remarks>A <see cref="Grid"/> subclass, because only a subclass can set the cursor (<c>ProtectedCursor</c>).</remarks>
public sealed partial class ResizeGrip : Grid
{
    private double? _start;

    public ResizeGrip()
    {
        Width = 6;
        HorizontalAlignment = HorizontalAlignment.Right;
        // A background is necessary: without one, the area does not get pointer events.
        Background = new SolidColorBrush(Colors.Transparent);
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCaptureLost += (_, _) => _start = null;
    }

    /// <summary>
    /// <see langword="true"/> for a horizontal bar that changes the height of a row. Set it in XAML.
    /// </summary>
    public bool ResizesRows
    {
        get;
        set
        {
            field = value;
            Width = value ? double.NaN : 6;
            Height = value ? 6 : double.NaN;
            HorizontalAlignment = value ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
            ProtectedCursor = InputSystemCursor.Create(value ? InputSystemCursorShape.SizeNorthSouth : InputSystemCursorShape.SizeWestEast);
        }
    }

    /// <summary>
    /// Raised when a drag starts.
    /// </summary>
    public event EventHandler? DragStarted;

    /// <summary>
    /// Raised while the pointer moves. The value is the distance since the drag started: horizontal, or vertical with
    /// <see cref="ResizesRows"/>.
    /// </summary>
    public event EventHandler<double>? Dragged;

    /// <summary>
    /// Raised when the user releases the pointer at the end of a drag.
    /// </summary>
    public event EventHandler? DragCompleted;

    private double GetPosition(PointerRoutedEventArgs e)
    {
        Windows.Foundation.Point position = e.GetCurrentPoint(null).Position;
        return ResizesRows ? position.Y : position.X;
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        // The position is relative to the window, because the grip itself moves with the edge of the column.
        _start = GetPosition(e);
        CapturePointer(e.Pointer);
        DragStarted?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_start is { } start)
        {
            Dragged?.Invoke(this, GetPosition(e) - start);
            e.Handled = true;
        }
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        bool wasDragging = _start is not null;
        _start = null;
        ReleasePointerCapture(e.Pointer);
        e.Handled = true;
        if (wasDragging)
        {
            DragCompleted?.Invoke(this, EventArgs.Empty);
        }
    }
}