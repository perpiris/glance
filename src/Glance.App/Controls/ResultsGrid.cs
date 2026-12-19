using System.Globalization;

using Glance.App.ViewModels;
using Glance.Core.Query;

using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Glance.App.Controls;

/// <summary>
/// A virtualized, read-only grid for a <see cref="ResultSetViewModel"/>.
/// Only the visible rows have UI elements, and the rows of a page load when the user scrolls near the end.
/// </summary>
/// <remarks>See docs/adr/0001-custom-results-grid.md.</remarks>
public sealed partial class ResultsGrid : UserControl
{
    public static readonly DependencyProperty ResultProperty = DependencyProperty.Register(
        nameof(Result), typeof(object), typeof(ResultsGrid), new PropertyMetadata(null, OnResultChanged));

    private const double ColumnWidth = 180;
    private const double RowHeight = 28;

    // Load the next page when a row this close to the end gets a UI element.
    private const int LoadMoreDistance = 100;

    private readonly StackPanel _header = new() { Orientation = Orientation.Horizontal };
    private readonly ItemsRepeater _rows = new();
    private readonly RowFactory _rowFactory = new();
    private bool _isLoadQueued;

    public ResultsGrid()
    {
        _rows.ItemTemplate = _rowFactory;
        _rows.Layout = new StackLayout();
        _rows.ElementPrepared += OnElementPrepared;

        ScrollViewer vertical = new()
        {
            Content = _rows,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        Grid.SetRow(vertical, 1);

        Grid layout = new();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(_header);
        layout.Children.Add(vertical);

        // The header and the rows scroll horizontally together.
        Content = new ScrollViewer
        {
            Content = layout,
            HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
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

    private static TextBlock CreateCell()
    {
        return new TextBlock
        {
            Width = ColumnWidth,
            Padding = new Thickness(8, 4, 8, 4),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            MaxLines = 1,
        };
    }

    private void ShowResult(ResultSetViewModel? result)
    {
        _header.Children.Clear();

        IReadOnlyList<ResultColumn> columns = result?.Columns ?? [];
        foreach (ResultColumn column in columns)
        {
            TextBlock cell = CreateCell();
            cell.Text = column.Name;
            cell.FontWeight = FontWeights.SemiBold;
            _header.Children.Add(cell);
        }

        _rows.ItemsSource = result?.Rows;
    }

    private void OnElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        ResultSetViewModel? result = Result;
        if (result is null || result.IsComplete || _isLoadQueued || args.Index < result.Rows.Count - LoadMoreDistance)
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

    /// <summary>
    /// Creates and recycles the row elements: 1 horizontal panel of text cells for each visible row.
    /// </summary>
    private sealed partial class RowFactory : IElementFactory
    {
        private readonly Stack<StackPanel> _recycled = new();

        public UIElement GetElement(ElementFactoryGetArgs args)
        {
            ResultRow row = (ResultRow)args.Data;
            StackPanel panel = _recycled.Count > 0
                ? _recycled.Pop()
                : new StackPanel { Orientation = Orientation.Horizontal, Height = RowHeight };

            // A recycled panel can come from an earlier result with a different number of columns.
            while (panel.Children.Count > row.Values.Count)
            {
                panel.Children.RemoveAt(panel.Children.Count - 1);
            }

            while (panel.Children.Count < row.Values.Count)
            {
                panel.Children.Add(CreateCell());
            }

            for (int i = 0; i < row.Values.Count; i++)
            {
                TextBlock cell = (TextBlock)panel.Children[i];
                object? value = row.Values[i];
                cell.Text = Format(value);
                cell.Opacity = value is null ? 0.5 : 1;
            }

            return panel;
        }

        public void RecycleElement(ElementFactoryRecycleArgs args)
        {
            _recycled.Push((StackPanel)args.Element);
        }
    }
}