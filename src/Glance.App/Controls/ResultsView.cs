using Glance.App.ViewModels;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Glance.App.Controls;

/// <summary>
/// Shows 1 <see cref="ResultsGrid"/> for each result set of a run, one below the other, as in SSMS.
/// The grids share the height. If they would be lower than <see cref="MinGridHeight"/>, the view scrolls.
/// </summary>
public sealed partial class ResultsView : UserControl
{
    public static readonly DependencyProperty RunProperty = DependencyProperty.Register(
        nameof(Run), typeof(object), typeof(ResultsView), new PropertyMetadata(null, OnRunChanged));

    private const double MinGridHeight = 200;

    private readonly Grid _grids = new() { RowSpacing = 8 };
    private readonly ScrollViewer _scrollViewer;

    public ResultsView()
    {
        _scrollViewer = new ScrollViewer
        {
            Content = _grids,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        _scrollViewer.SizeChanged += OnSizeChanged;
        Content = _scrollViewer;
    }

    /// <summary>
    /// The <see cref="QueryRunViewModel"/> to show, or <see langword="null"/>.
    /// </summary>
    public QueryRunViewModel? Run
    {
        get => (QueryRunViewModel?)GetValue(RunProperty);
        set => SetValue(RunProperty, value);
    }

    private static void OnRunChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        ((ResultsView)sender).ShowRun(args.NewValue as QueryRunViewModel);
    }

    private void ShowRun(QueryRunViewModel? run)
    {
        _grids.Children.Clear();
        _grids.RowDefinitions.Clear();

        IReadOnlyList<ResultSetViewModel> resultSets = run?.ResultSets ?? [];
        for (int i = 0; i < resultSets.Count; i++)
        {
            _grids.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            ResultsGrid grid = new() { Result = resultSets[i] };
            Grid.SetRow(grid, i);
            _grids.Children.Add(grid);
        }

        UpdateHeight();
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateHeight();
    }

    private void UpdateHeight()
    {
        double needed = _grids.RowDefinitions.Count * MinGridHeight;
        _grids.Height = Math.Max(_scrollViewer.ActualHeight, needed);
    }
}