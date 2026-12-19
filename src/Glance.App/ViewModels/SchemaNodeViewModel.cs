using System.Collections.ObjectModel;

using Glance.Core.Mvvm;
using Glance.Core.Schema;

namespace Glance.App.ViewModels;

/// <summary>
/// 1 node of the schema tree. A node with a loader gets its children when the user expands it for the first time.
/// </summary>
public sealed class SchemaNodeViewModel : ObservableObject
{
    private Func<Task<IReadOnlyList<SchemaNodeViewModel>>>? _loadChildren;

    /// <summary>
    /// Creates a node whose children are known now.
    /// </summary>
    public SchemaNodeViewModel(string text, string detail, IEnumerable<SchemaNodeViewModel> children)
    {
        ArgumentNullException.ThrowIfNull(children);
        Text = text;
        Detail = detail;
        Children = [.. children];
    }

    /// <summary>
    /// Creates a node whose children load when the user expands it.
    /// </summary>
    public SchemaNodeViewModel(string text, string detail, Func<Task<IReadOnlyList<SchemaNodeViewModel>>> loadChildren)
    {
        ArgumentNullException.ThrowIfNull(loadChildren);
        Text = text;
        Detail = detail;
        Children = [];
        _loadChildren = loadChildren;
        HasUnrealizedChildren = true;
    }

    public string Text { get; }

    /// <summary>
    /// Secondary text after <see cref="Text"/>, for example the data type of a column.
    /// </summary>
    public string Detail
    {
        get;
        set => SetProperty(ref field, value);
    }

    public ObservableCollection<SchemaNodeViewModel> Children { get; }

    /// <summary>
    /// The glyph of the icon before the text (see <see cref="SchemaIcons"/>), or empty for no icon.
    /// </summary>
    public string Icon { get; init; } = "";

    /// <summary>
    /// The table or view of this node, or <see langword="null"/> for a folder, a column or an index.
    /// </summary>
    public SchemaObject? SchemaObject { get; init; }

    /// <summary>
    /// The database of a root node, or <see langword="null"/> for all other nodes.
    /// </summary>
    public DatabaseViewModel? Database { get; init; }

    /// <summary>
    /// The text of the tooltip, or <see langword="null"/> for none.
    /// </summary>
    public string? ToolTip { get; init; }

    public bool IsExpanded
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>
    /// <see langword="true"/> until the children of a node with a loader are loaded.
    /// </summary>
    public bool HasUnrealizedChildren
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>
    /// Loads the children once. The loader must not throw: it returns an error node instead.
    /// </summary>
    public async Task LoadChildrenAsync()
    {
        Func<Task<IReadOnlyList<SchemaNodeViewModel>>>? loadChildren = _loadChildren;
        if (loadChildren is null)
        {
            return;
        }

        // Clear it first, so a second Expanding event during the load does nothing.
        _loadChildren = null;
        foreach (SchemaNodeViewModel child in await loadChildren())
        {
            Children.Add(child);
        }

        HasUnrealizedChildren = false;
    }
}