namespace Glance.Core.Editor;

/// <summary>
/// The text of an editor and its selection, as a step that undo can go back to.
/// </summary>
public readonly record struct EditorState(string Text, int SelectionStart, int SelectionLength);