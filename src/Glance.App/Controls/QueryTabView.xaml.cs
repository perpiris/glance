using Glance.App.ViewModels;

using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

using Windows.System;
using Windows.UI.Core;

namespace Glance.App.Controls;

/// <summary>
/// The content of 1 query tab: the buttons, the editor, the results and the status line.
/// </summary>
public sealed partial class QueryTabView : UserControl
{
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
        Editor.PreviewKeyDown += OnEditorPreviewKeyDown;
        Editor.SqlChanged += (_, _) => Tab.Sql = Editor.Text;
        Editor.SelectionChanged += (_, _) => Tab.SelectedSql = Editor.SelectedSql;
        Loaded += (_, _) => Editor.Focus(FocusState.Programmatic);
    }

    public QueryTabViewModel Tab { get; }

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