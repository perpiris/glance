using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Glance.App.Controls;

/// <summary>
/// A thin area at the right edge of a column header or a pane. Drag it to change the width of the column or the pane.
/// </summary>
/// <remarks>A <see cref="Grid"/> subclass, because only a subclass can set the cursor (<c>ProtectedCursor</c>).</remarks>
public sealed partial class ResizeGrip : Grid
{
    private double? _startX;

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
        PointerCaptureLost += (_, _) => _startX = null;
    }

    /// <summary>
    /// Raised when a drag starts.
    /// </summary>
    public event EventHandler? DragStarted;

    /// <summary>
    /// Raised while the pointer moves. The value is the horizontal distance since the drag started.
    /// </summary>
    public event EventHandler<double>? Dragged;

    /// <summary>
    /// Raised when the user releases the pointer at the end of a drag.
    /// </summary>
    public event EventHandler? DragCompleted;

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        // The position is relative to the window, because the grip itself moves with the edge of the column.
        _startX = e.GetCurrentPoint(null).Position.X;
        CapturePointer(e.Pointer);
        DragStarted?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_startX is { } startX)
        {
            Dragged?.Invoke(this, e.GetCurrentPoint(null).Position.X - startX);
            e.Handled = true;
        }
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        bool wasDragging = _startX is not null;
        _startX = null;
        ReleasePointerCapture(e.Pointer);
        e.Handled = true;
        if (wasDragging)
        {
            DragCompleted?.Invoke(this, EventArgs.Empty);
        }
    }
}