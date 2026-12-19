using Glance.Core.Editor;

using Xunit;

namespace Glance.Core.Tests.Editor;

public class EditHistoryTests
{
    private readonly EditHistory _history = new();
    private EditorState _state = new("", 0, 0);

    [Fact]
    public void UndoRemovesTypedCharactersAsOneStep()
    {
        Type("SELECT 1");

        Assert.Equal(new EditorState("", 0, 0), _history.Undo(_state));
        Assert.False(_history.CanUndo);
    }

    [Fact]
    public void ANewLineStartsANewStep()
    {
        Type("a\rb");

        Assert.Equal(new EditorState("a\r", 2, 0), _history.Undo(_state));
        Assert.Equal(new EditorState("a", 1, 0), _history.Undo(new EditorState("a\r", 2, 0)));
        Assert.Equal(new EditorState("", 0, 0), _history.Undo(new EditorState("a", 1, 0)));
    }

    [Fact]
    public void BackspaceInARowIsOneStep()
    {
        Type("abc");
        Change(new EditorState("ab", 2, 0));
        Change(new EditorState("a", 1, 0));

        Assert.Equal(new EditorState("abc", 3, 0), _history.Undo(_state));
    }

    [Fact]
    public void AnInsertAtAnotherPlaceIsANewStep()
    {
        Type("ac");
        // The caret moves to position 1 before the next character.
        _state = _state with { SelectionStart = 1 };
        Change(new EditorState("abc", 2, 0));

        Assert.Equal(new EditorState("ac", 1, 0), _history.Undo(_state));
    }

    [Fact]
    public void APasteIsItsOwnStep()
    {
        Type("a");
        Change(new EditorState("a FROM t", 8, 0));

        Assert.Equal(new EditorState("a", 1, 0), _history.Undo(_state));
    }

    [Fact]
    public void RedoGoesForwardAgainAndANewChangeClearsIt()
    {
        Type("a");
        EditorState typed = _state;
        EditorState? undone = _history.Undo(typed);

        Assert.Equal(typed, _history.Redo(undone!.Value));
        Assert.Equal(undone, _history.Undo(typed));

        _state = undone.Value;
        Type("b");
        Assert.False(_history.CanRedo);
    }

    [Fact]
    public void KeepsAtMostMaxSteps()
    {
        for (int i = 0; i < EditHistory.MaxSteps + 5; i++)
        {
            Change(new EditorState(_state.Text + "x\r", _state.Text.Length + 2, 0));
        }

        int steps = 0;
        while (_history.Undo(_state) is { } previous)
        {
            _state = previous;
            steps++;
        }

        Assert.Equal(EditHistory.MaxSteps, steps);
    }

    private void Type(string text)
    {
        foreach (char c in text)
        {
            int caret = _state.SelectionStart;
            Change(new EditorState(_state.Text.Insert(caret, c.ToString()), caret + 1, 0));
        }
    }

    private void Change(EditorState after)
    {
        _history.Record(_state, after);
        _state = after;
    }
}