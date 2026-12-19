using Glance.App.ViewModels;

using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

using Windows.System;
using Windows.UI.Core;

namespace Glance.App.Controls;

/// <summary>
/// The content of 1 query tab: the buttons, the editor, the results and the status line.
/// </summary>
public sealed partial class QueryTabView : UserControl
{
    private const double MinEditorHeight = 60;
    private const double MinResultsHeight = 120;

    private double _editorHeightAtDragStart;
    private bool _isFollowingEditorScroll;

    public QueryTabView(QueryTabViewModel tab)
    {
        Tab = tab;
        InitializeComponent();
        if (tab.Sql.Length > 0)
        {
            Editor.SetText(tab.Sql);
        }

        // Connected here and not in XAML: on a clean checkout, `dotnet format` runs before the XAML compiler
        // creates the connection code, and then reports the handlers as unused (IDE0051).
        Editor.GetCompletion = Tab.Database.GetCompletionAsync;
        Editor.PreviewKeyDown += OnEditorPreviewKeyDown;
        Editor.SqlChanged += (_, _) =>
        {
            Tab.Sql = Editor.Text;
            ShowLineNumbers();
        };
        Editor.SelectionChanged += (_, _) => Tab.SelectedSql = Editor.SelectedSql;
        Loaded += (_, _) =>
        {
            Editor.Focus(FocusState.Programmatic);
            FollowEditorScroll();
        };
        EditorGrip.DragStarted += (_, _) => _editorHeightAtDragStart = EditorRow.ActualHeight;
        EditorGrip.Dragged += (_, distance) => EditorRow.Height = new GridLength(
            Math.Clamp(_editorHeightAtDragStart + distance, MinEditorHeight, Math.Max(MinEditorHeight, Root.ActualHeight - MinResultsHeight)));
        ShowLineNumbers();
        ManualCommitButton.Click += OnManualCommitClick;
        // The Query menu can also change the mode.
        Tab.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(QueryTabViewModel.IsManualCommit))
            {
                ManualCommitButton.IsChecked = Tab.IsManualCommit;
            }
            else if (e.PropertyName == nameof(QueryTabViewModel.StatusKind))
            {
                VisualStateManager.GoToState(this, Tab.StatusKind.ToString(), useTransitions: false);
            }
        };
    }

    public QueryTabViewModel Tab { get; }

    /// <summary>
    /// The editor of the tab, for the commands of the Edit menu.
    /// </summary>
    public SqlEditor SqlEditor => Editor;

    private async void OnManualCommitClick(object sender, RoutedEventArgs e)
    {
        // The button changes its state on the click. If the user cancels the question, it goes back.
        await Tab.SetManualCommitAsync(ManualCommitButton.IsChecked == true);
        ManualCommitButton.IsChecked = Tab.IsManualCommit;
    }

    public static string IconOf(QueryStatusKind kind)
    {
        return kind switch
        {
            QueryStatusKind.Running => "\uE916",
            QueryStatusKind.Success => "\uE73E",
            QueryStatusKind.Error => "\uEA39",
            QueryStatusKind.Cancelled => "\uE711",
            _ => "\uE946",
        };
    }

    private void ShowLineNumbers()
    {
        int count = 1 + Editor.Text.Count(c => c == '\r');
        LineNumbers.Text = string.Join("\n", Enumerable.Range(1, count));
    }

    /// <summary>
    /// Moves the line numbers with the scroll position of the editor. The ScrollViewer is a part of the RichEditBox template.
    /// </summary>
    private void FollowEditorScroll()
    {
        if (_isFollowingEditorScroll || FindDescendant<ScrollViewer>(Editor) is not { } editorScroll)
        {
            return;
        }

        _isFollowingEditorScroll = true;
        editorScroll.ViewChanged += (_, _) => LineNumberScroll.ChangeView(null, editorScroll.VerticalOffset, null, disableAnimation: true);
    }

    private static T? FindDescendant<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
            {
                return match;
            }

            if (FindDescendant<T>(child) is { } descendant)
            {
                return descendant;
            }
        }

        return null;
    }

    private void OnEditorPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        bool isControlDown = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);
        if (e.Key == VirtualKey.Enter && isControlDown)
        {
            // Without this, the editor also adds a new line.
            e.Handled = true;
            if (Tab.RunCommand.CanExecute(null))
            {
                Tab.RunCommand.Execute(null);
            }
        }
    }
}