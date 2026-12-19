using System.Globalization;

using Glance.App.ViewModels;
using Glance.Core.Grid;
using Glance.Core.Query;

using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI.Core;

namespace Glance.App.Controls;

/// <summary>
/// A virtualized, read-only grid for a <see cref="ResultSetViewModel"/>, with resizable columns, cell and row selection,
/// keyboard navigation and copy. Only the visible rows have UI elements, and the rows of a page load when the user
/// scrolls near the end.
/// </summary>
/// <remarks>See docs/adr/0001-custom-results-grid.md.</remarks>
public sealed partial class ResultsGrid : UserControl
{
    public static readonly DependencyProperty ResultProperty = DependencyProperty.Register(
        nameof(Result), typeof(object), typeof(ResultsGrid), new PropertyMetadata(null, OnResultChanged));

    private const double DefaultColumnWidth = 180;
    private const double MinColumnWidth = 40;
    private const double RowNumberWidth = 56;
    private const double RowHeight = 28;

    // Load the next page when a row this close to the end gets a UI element.
    private const int LoadMoreDistance = 100;

    private readonly StackPanel _header = new() { Orientation = Orientation.Horizontal };
    private readonly Border _corner;
    private readonly ScrollViewer _headerScroll;
    private readonly ItemsRepeater _rows = new();
    private readonly ScrollViewer _scroll;
    private readonly HashSet<StackPanel> _realizedRows = [];
    private readonly GridSelection _selection = new();
    private readonly Brush _transparentBrush = new SolidColorBrush(Colors.Transparent);
    private readonly Brush _currentBrush;
    private readonly Brush _selectedBrush;
    private readonly Brush _frozenBrush;
    private readonly Brush _secondaryTextBrush;
    private double[] _widths = [];
    private bool _isLoadQueued;

    public ResultsGrid()
    {
        ResourceDictionary resources = Application.Current.Resources;
        _currentBrush = (Brush)resources["AccentFillColorDefaultBrush"];
        _selectedBrush = new SolidColorBrush(((SolidColorBrush)_currentBrush).Color) { Opacity = 0.25 };
        _frozenBrush = (Brush)resources["SolidBackgroundFillColorBaseBrush"];
        _secondaryTextBrush = (Brush)resources["TextFillColorSecondaryBrush"];

        // The corner above the row numbers. Like the row numbers, it does not scroll horizontally.
        _corner = new Border { Width = RowNumberWidth, Height = RowHeight, Background = _frozenBrush, RenderTransform = new TranslateTransform() };
        Canvas.SetZIndex(_corner, 1);

        _rows.ItemTemplate = new RowFactory(this);
        _rows.Layout = new StackLayout();
        _rows.ElementPrepared += OnElementPrepared;
        _rows.ElementIndexChanged += OnElementIndexChanged;
        _rows.ElementClearing += (_, args) => _realizedRows.Remove((StackPanel)args.Element);
        // The ScrollViewer can mark a press as handled, so the grid asks for handled events too.
        _rows.AddHandler(PointerPressedEvent, new PointerEventHandler(OnRowsPointerPressed), handledEventsToo: true);

        // 1 ScrollViewer for both directions, so the vertical scroll bar is always at the right edge.
        _scroll = new ScrollViewer
        {
            Content = _rows,
            HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        _scroll.ViewChanged += OnScrollViewChanged;
        Grid.SetRow(_scroll, 1);

        // The header follows the horizontal offset of the rows. The user cannot scroll it alone.
        _headerScroll = new ScrollViewer
        {
            Content = _header,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        Grid layout = new();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(_headerScroll);
        layout.Children.Add(_scroll);
        Content = layout;

        // The grid takes the keyboard focus on a click, so the arrow keys and Ctrl+C come to it.
        IsTabStop = true;
        KeyDown += OnKeyDown;
    }

    /// <summary>
    /// The <see cref="ResultSetViewModel"/> to show, or <see langword="null"/>.
    /// </summary>
    public ResultSetViewModel? Result
    {
        get => (ResultSetViewModel?)GetValue(ResultProperty);
        set => SetValue(ResultProperty, value);
    }

    private static void OnResultChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        ((ResultsGrid)sender).ShowResult(args.NewValue as ResultSetViewModel);
    }

    private static string Format(object? value)
    {
        return value switch
        {
            null => "NULL",
            byte[] bytes => $"(blob, {bytes.Length} bytes)",
            IFormattable formattable => formattable.ToString(null, CultureInfo.CurrentCulture),
            _ => value.ToString() ?? "",
        };
    }

    private static string FormatForCopy(object? value)
    {
        // An empty cell in Excel, and not the text "NULL".
        return value is null ? "" : Format(value);
    }

    private static TextBlock CreateText()
    {
        return new TextBlock
        {
            Padding = new Thickness(8, 4, 8, 4),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            MaxLines = 1,
        };
    }

    private static bool IsKeyDown(VirtualKey key)
    {
        return InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
    }

    /// <summary>
    /// Finds the row and the column of the element under the pointer. The column is -1 for the row number.
    /// </summary>
    private static bool TryFindCell(DependencyObject? element, out int row, out int column)
    {
        row = -1;
        column = int.MinValue;
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is Border { Tag: int cellColumn } && column == int.MinValue)
            {
                column = cellColumn;
            }
            else if (current is StackPanel { Tag: int rowIndex })
            {
                row = rowIndex;
                return column != int.MinValue;
            }
        }

        return false;
    }

    private void ShowResult(ResultSetViewModel? result)
    {
        _selection.Clear();
        IReadOnlyList<ResultColumn> columns = result?.Columns ?? [];
        _widths = [.. columns.Select(_ => DefaultColumnWidth)];
        BuildHeader(columns);
        _rows.ItemsSource = result?.Rows;
        _scroll.ChangeView(0, 0, null, disableAnimation: true);
    }

    private void BuildHeader(IReadOnlyList<ResultColumn> columns)
    {
        _header.Children.Clear();
        _header.Children.Add(_corner);

        for (int i = 0; i < columns.Count; i++)
        {
            TextBlock name = CreateText();
            name.Text = columns[i].Name;
            name.FontWeight = FontWeights.SemiBold;

            int column = i;
            double startWidth = 0;
            ResizeGrip grip = new();
            grip.DragStarted += (_, _) => startWidth = _widths[column];
            grip.Dragged += (_, distance) => SetColumnWidth(column, startWidth + distance);

            Grid cell = new() { Width = _widths[i], Height = RowHeight };
            cell.Children.Add(name);
            cell.Children.Add(grip);
            _header.Children.Add(cell);
        }
    }

    private void SetColumnWidth(int column, double width)
    {
        width = Math.Max(MinColumnWidth, width);
        _widths[column] = width;
        // Child 0 is the corner or the row number, so column i is child i + 1.
        ((FrameworkElement)_header.Children[column + 1]).Width = width;
        foreach (StackPanel panel in _realizedRows)
        {
            ((FrameworkElement)panel.Children[column + 1]).Width = width;
        }
    }

    private void OnElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        StackPanel panel = (StackPanel)args.Element;
        _realizedRows.Add(panel);
        for (int i = 0; i < _widths.Length && i + 1 < panel.Children.Count; i++)
        {
            ((FrameworkElement)panel.Children[i + 1]).Width = _widths[i];
        }

        ((TranslateTransform)panel.Children[0].RenderTransform).X = _scroll.HorizontalOffset;
        SetRowIndex(panel, args.Index);
        LoadMoreIfNearTheEnd(args.Index);
    }

    private void OnElementIndexChanged(ItemsRepeater sender, ItemsRepeaterElementIndexChangedEventArgs args)
    {
        SetRowIndex((StackPanel)args.Element, args.NewIndex);
    }

    private void SetRowIndex(StackPanel panel, int index)
    {
        panel.Tag = index;
        ((TextBlock)((Border)panel.Children[0]).Child).Text = (index + 1).ToString(CultureInfo.CurrentCulture);
        UpdateRowVisuals(panel);
    }

    private void LoadMoreIfNearTheEnd(int index)
    {
        ResultSetViewModel? result = Result;
        if (result is null || result.IsComplete || _isLoadQueued || index < result.Rows.Count - LoadMoreDistance)
        {
            return;
        }

        // ElementPrepared runs during the layout pass, and Microsoft.Data.Sqlite reads synchronously.
        // If a page is added to the rows during the layout pass, the ItemsRepeater shows only its first row.
        // So the page loads after the layout pass, and only 1 load waits at a time.
        _isLoadQueued = true;
        DispatcherQueue.TryEnqueue(async () =>
        {
            _isLoadQueued = false;
            await result.LoadMoreAsync();
        });
    }

    private void OnScrollViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        double offset = _scroll.HorizontalOffset;
        _headerScroll.ChangeView(offset, null, null, disableAnimation: true);

        // The corner and the row numbers move back by the offset, so they stay at the left edge.
        ((TranslateTransform)_corner.RenderTransform).X = offset;
        foreach (StackPanel panel in _realizedRows)
        {
            ((TranslateTransform)panel.Children[0].RenderTransform).X = offset;
        }
    }

    private void OnRowsPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        Focus(FocusState.Pointer);
        if (Result is not { } result || !TryFindCell(e.OriginalSource as DependencyObject, out int row, out int column))
        {
            return;
        }

        bool extend = IsKeyDown(VirtualKey.Shift);
        if (column < 0)
        {
            _selection.SelectRow(row, extend, result.Columns.Count);
        }
        else
        {
            _selection.Select(new CellPosition(row, column), extend);
        }

        UpdateSelectionVisuals();
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (Result is not { } result)
        {
            return;
        }

        bool control = IsKeyDown(VirtualKey.Control);
        bool shift = IsKeyDown(VirtualKey.Shift);
        int page = Math.Max(1, (int)(_scroll.ViewportHeight / RowHeight) - 1);
        (int Rows, int Columns)? move = e.Key switch
        {
            VirtualKey.Up => (-1, 0),
            VirtualKey.Down => (1, 0),
            VirtualKey.Left => (0, -1),
            VirtualKey.Right => (0, 1),
            VirtualKey.PageUp => (-page, 0),
            VirtualKey.PageDown => (page, 0),
            VirtualKey.Home => (control ? int.MinValue : 0, int.MinValue),
            VirtualKey.End => (control ? int.MaxValue : 0, int.MaxValue),
            _ => null,
        };

        if (move is { } step)
        {
            _selection.Move(step.Rows, step.Columns, shift, result.Rows.Count, result.Columns.Count);
            UpdateSelectionVisuals();
            ScrollIntoView(_selection.Current);
        }
        else if (control && e.Key == VirtualKey.A)
        {
            _selection.SelectAll(result.Rows.Count, result.Columns.Count);
            UpdateSelectionVisuals();
        }
        else if (control && e.Key == VirtualKey.C)
        {
            CopySelection(result, includeColumnNames: shift);
        }
        else
        {
            return;
        }

        e.Handled = true;
    }

    private void CopySelection(ResultSetViewModel result, bool includeColumnNames)
    {
        if (_selection.Range is not { } range)
        {
            return;
        }

        string text = TabularText.Write(
            [.. result.Columns.Select(c => c.Name)],
            [.. result.Rows.Select(r => r.Values)],
            range,
            includeColumnNames,
            FormatForCopy);
        DataPackage package = new();
        package.SetText(text);
        Clipboard.SetContent(package);
    }

    private void ScrollIntoView(CellPosition? cell)
    {
        if (cell is not { } position)
        {
            return;
        }

        double top = position.Row * RowHeight;
        double vertical = _scroll.VerticalOffset;
        double? newVertical = top < vertical ? top
            : top + RowHeight > vertical + _scroll.ViewportHeight ? top + RowHeight - _scroll.ViewportHeight
            : null;

        // The row numbers cover the left edge of the visible area, so a cell is visible only to the right of them.
        double left = RowNumberWidth + _widths.Take(position.Column).Sum();
        double right = left + _widths[position.Column];
        double horizontal = _scroll.HorizontalOffset;
        double? newHorizontal = left < horizontal + RowNumberWidth ? left - RowNumberWidth
            : right > horizontal + _scroll.ViewportWidth ? right - _scroll.ViewportWidth
            : null;

        if (newVertical is not null || newHorizontal is not null)
        {
            _scroll.ChangeView(newHorizontal, newVertical, null, disableAnimation: true);
        }
    }

    private void UpdateSelectionVisuals()
    {
        foreach (StackPanel panel in _realizedRows)
        {
            UpdateRowVisuals(panel);
        }
    }

    private void UpdateRowVisuals(StackPanel panel)
    {
        int row = (int)panel.Tag;
        CellRange? range = _selection.Range;
        CellPosition? current = _selection.Current;
        for (int column = 0; column + 1 < panel.Children.Count; column++)
        {
            Border cell = (Border)panel.Children[column + 1];
            cell.Background = range is { } r && r.Contains(row, column) ? _selectedBrush : _transparentBrush;
            cell.BorderBrush = current == new CellPosition(row, column) ? _currentBrush : _transparentBrush;
        }
    }

    /// <summary>
    /// Creates and recycles the row elements: 1 horizontal panel for each visible row, with the row number and 1 cell for
    /// each column. The grid sets the widths, the row number and the selection in <see cref="OnElementPrepared"/>.
    /// </summary>
    private sealed partial class RowFactory(ResultsGrid grid) : IElementFactory
    {
        private readonly Stack<StackPanel> _recycled = new();

        public UIElement GetElement(ElementFactoryGetArgs args)
        {
            ResultRow row = (ResultRow)args.Data;
            StackPanel panel = _recycled.Count > 0 ? _recycled.Pop() : CreatePanel();

            // A recycled panel can come from an earlier result with a different number of columns.
            while (panel.Children.Count > row.Values.Count + 1)
            {
                panel.Children.RemoveAt(panel.Children.Count - 1);
            }

            for (int column = panel.Children.Count - 1; column < row.Values.Count; column++)
            {
                panel.Children.Add(new Border { Tag = column, BorderThickness = new Thickness(1), Child = CreateText() });
            }

            for (int i = 0; i < row.Values.Count; i++)
            {
                TextBlock text = (TextBlock)((Border)panel.Children[i + 1]).Child;
                object? value = row.Values[i];
                text.Text = Format(value);
                text.Opacity = value is null ? 0.5 : 1;
            }

            return panel;
        }

        public void RecycleElement(ElementFactoryRecycleArgs args)
        {
            _recycled.Push((StackPanel)args.Element);
        }

        private StackPanel CreatePanel()
        {
            TextBlock number = CreateText();
            number.HorizontalAlignment = HorizontalAlignment.Right;
            number.Foreground = grid._secondaryTextBrush;

            // Tag -1 marks the row number. It covers the cells under it while the grid scrolls horizontally.
            Border rowNumber = new()
            {
                Tag = -1,
                Width = RowNumberWidth,
                Background = grid._frozenBrush,
                RenderTransform = new TranslateTransform(),
                Child = number,
            };
            Canvas.SetZIndex(rowNumber, 1);

            StackPanel panel = new() { Orientation = Orientation.Horizontal, Height = RowHeight };
            panel.Children.Add(rowNumber);
            return panel;
        }
    }
}