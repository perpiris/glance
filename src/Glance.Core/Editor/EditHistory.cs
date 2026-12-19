namespace Glance.Core.Editor;

/// <summary>
/// The undo and redo steps of an editor.
/// </summary>
/// <remarks>
/// The SQL editor keeps its own history because the colors of the syntax highlighting would be steps in the history of
/// the WinUI text control. See docs/adr/0002-sql-editor.md.
/// Typed characters join 1 step until a new line, so undo removes a line of typing and not 1 character. Backspace in a
/// row also joins 1 step. Any other change, for example a paste or a deleted selection, is its own step.
/// </remarks>
public sealed class EditHistory
{
    /// <summary>
    /// The maximum number of undo steps. The oldest step goes when a new step comes.
    /// </summary>
    public const int MaxSteps = 100;

    private readonly LinkedList<EditorState> _undo = new();
    private readonly Stack<EditorState> _redo = new();
    private EditKind _lastKind = EditKind.Other;
    private EditorState? _lastState;

    private enum EditKind
    {
        Typing,
        Backspace,
        Other,
    }

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>
    /// Records a change of the text.
    /// </summary>
    /// <param name="before">The state before the change.</param>
    /// <param name="after">The state after the change.</param>
    public void Record(EditorState before, EditorState after)
    {
        EditKind kind = GetKind(before, after);
        bool joins = kind != EditKind.Other && kind == _lastKind && before == _lastState;
        if (!joins)
        {
            _undo.AddLast(before);
            if (_undo.Count > MaxSteps)
            {
                _undo.RemoveFirst();
            }
        }

        _redo.Clear();
        _lastKind = kind;
        _lastState = after;
    }

    /// <summary>
    /// Returns the state to show for undo, or <see langword="null"/> if there is no step.
    /// </summary>
    /// <param name="current">The state now, which redo goes back to.</param>
    public EditorState? Undo(EditorState current)
    {
        if (_undo.Last is not { } step)
        {
            return null;
        }

        _undo.RemoveLast();
        _redo.Push(current);
        EndStep();
        return step.Value;
    }

    /// <summary>
    /// Returns the state to show for redo, or <see langword="null"/> if there is no step.
    /// </summary>
    /// <param name="current">The state now, which undo goes back to.</param>
    public EditorState? Redo(EditorState current)
    {
        if (!_redo.TryPop(out EditorState step))
        {
            return null;
        }

        _undo.AddLast(current);
        EndStep();
        return step;
    }

    private static EditKind GetKind(EditorState before, EditorState after)
    {
        if (before.SelectionLength != 0)
        {
            return EditKind.Other;
        }

        int caret = before.SelectionStart;
        ReadOnlySpan<char> old = before.Text;
        ReadOnlySpan<char> text = after.Text;
        if (text.Length == old.Length + 1
            && after.SelectionStart == caret + 1
            && text[caret] is not ('\r' or '\n')
            && IsSameAround(old, text, caret, caret + 1))
        {
            return EditKind.Typing;
        }

        bool isBackspace = text.Length == old.Length - 1
            && caret > 0
            && after.SelectionStart == caret - 1
            && IsSameAround(text, old, caret - 1, caret);
        return isBackspace ? EditKind.Backspace : EditKind.Other;
    }

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="longer"/> is <paramref name="shorter"/> with 1 character more at
    /// <paramref name="start"/>.
    /// </summary>
    private static bool IsSameAround(ReadOnlySpan<char> shorter, ReadOnlySpan<char> longer, int start, int end)
    {
        return start <= shorter.Length
            && longer[..start].SequenceEqual(shorter[..start])
            && longer[end..].SequenceEqual(shorter[start..]);
    }

    private void EndStep()
    {
        // After undo or redo, the next change is a new step.
        _lastKind = EditKind.Other;
        _lastState = null;
    }
}