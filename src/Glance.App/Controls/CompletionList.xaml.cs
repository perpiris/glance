using Glance.App.ViewModels;
using Glance.Core.Editor;

using Microsoft.UI.Xaml.Controls;

namespace Glance.App.Controls;

/// <summary>
/// The autocomplete list of the SQL editor. The editor keeps the keyboard focus and moves the selection.
/// </summary>
public sealed partial class CompletionList : UserControl
{
    public CompletionList()
    {
        InitializeComponent();
        // Connected here and not in XAML, as in the other views (see MainWindow).
        Items.ItemClick += (_, e) => ItemClicked?.Invoke(this, (CompletionItem)e.ClickedItem);
    }

    /// <summary>
    /// Raised when the user clicks an item.
    /// </summary>
    public event EventHandler<CompletionItem>? ItemClicked;

    public CompletionItem? SelectedItem => Items.SelectedItem as CompletionItem;

    public static string IconOf(CompletionKind kind)
    {
        return kind switch
        {
            CompletionKind.Table => SchemaIcons.Table,
            CompletionKind.View => SchemaIcons.View,
            CompletionKind.Column => "\uE8C1",
            _ => "\uE943",
        };
    }

    public void Show(IReadOnlyList<CompletionItem> items)
    {
        Items.ItemsSource = items;
        Items.SelectedIndex = 0;
        Items.ScrollIntoView(items[0]);
    }

    /// <summary>
    /// Moves the selection by <paramref name="step"/> items, and stops at the first and the last item.
    /// </summary>
    public void MoveSelection(int step)
    {
        if (Items.ItemsSource is not IReadOnlyList<CompletionItem> items || items.Count == 0)
        {
            return;
        }

        Items.SelectedIndex = Math.Clamp(Items.SelectedIndex + step, 0, items.Count - 1);
        Items.ScrollIntoView(Items.SelectedItem);
    }
}