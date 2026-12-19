using Glance.Core.Editor;
using Glance.Core.Sql;

using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;

namespace Glance.App.Controls;

/// <summary>
/// A plain-text SQL editor with syntax highlighting, based on <see cref="RichEditBox"/>.
/// </summary>
/// <remarks>
/// The colors are character formats in the document, and the control would record them as undo steps. So the built-in
/// undo is off, and <see cref="EditHistory"/> keeps the steps. See docs/adr/0002-sql-editor.md.
/// </remarks>
public sealed partial class SqlEditor : RichEditBox
{
    /// <summary>
    /// The fixed height of 1 line, in pixels. The line numbers beside the editor use the same height.
    /// </summary>
    public const double LineHeight = 19;

    private readonly EditHistory _history = new();
    private EditorState _state = new("", 0, 0);
    private bool _isUpdating;

    public SqlEditor()
    {
        Document.UndoLimit = 0;
        DisabledFormattingAccelerators = DisabledFormattingAccelerators.All;

        // A fixed line height, so the line numbers stay beside their lines. RichEdit measures it in points.
        ITextParagraphFormat paragraph = Document.GetDefaultParagraphFormat();
        paragraph.SetLineSpacing(LineSpacingRule.Exactly, (float)(LineHeight * 0.75));
        Document.SetDefaultParagraphFormat(paragraph);

        TextChanged += OnTextChanged;
        SelectionChanged += OnSelectionChanged;
        Paste += OnPaste;
        PreviewKeyDown += OnPreviewKeyDown;
        ActualThemeChanged += (_, _) => Highlight(_state.Text);
    }

    /// <summary>
    /// Raised when the text changes, but not for a change of the colors only.
    /// </summary>
    public event EventHandler? SqlChanged;

    /// <summary>
    /// The text. Lines end with <c>\r</c>.
    /// </summary>
    public string Text => _state.Text;

    /// <summary>
    /// The selected text, or an empty string.
    /// </summary>
    public string SelectedSql => _state.Text.Substring(_state.SelectionStart, _state.SelectionLength);

    /// <summary>
    /// Replaces the text, for example with a query from the history. The caret goes to the start.
    /// </summary>
    public void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Show(new EditorState(text, 0, 0));
    }

    private static bool IsKeyDown(VirtualKey key)
    {
        return InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
    }

    private EditorState ReadState()
    {
        Document.GetText(TextGetOptions.None, out string text);
        // The document always ends with a paragraph mark that the user cannot remove.
        if (text.EndsWith('\r'))
        {
            text = text[..^1];
        }

        ITextSelection selection = Document.Selection;
        int start = Math.Clamp(selection.StartPosition, 0, text.Length);
        int end = Math.Clamp(selection.EndPosition, start, text.Length);
        return new EditorState(text, start, end - start);
    }

    private void OnTextChanged(object sender, RoutedEventArgs e)
    {
        if (_isUpdating)
        {
            return;
        }

        EditorState after = ReadState();
        if (after.Text == _state.Text)
        {
            // Only the format changed.
            return;
        }

        _history.Record(_state, after);
        _state = after;
        Highlight(after.Text);
        SqlChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (_isUpdating)
        {
            return;
        }

        // While the user types, the selection can change before the text. TextChanged then records the new state.
        EditorState state = ReadState();
        if (state.Text == _state.Text)
        {
            _state = state;
        }
    }

    /// <summary>
    /// Undoes the last step, as Ctrl+Z does.
    /// </summary>
    public void Undo()
    {
        if (_history.Undo(_state) is { } state)
        {
            Show(state);
        }
    }

    /// <summary>
    /// Does the last undone step again, as Ctrl+Y does.
    /// </summary>
    public void Redo()
    {
        if (_history.Redo(_state) is { } state)
        {
            Show(state);
        }
    }

    public void Cut()
    {
        Document.Selection.Cut();
    }

    public void Copy()
    {
        Document.Selection.Copy();
    }

    /// <summary>
    /// Pastes the text of the clipboard as plain text, as Ctrl+V does.
    /// </summary>
    public async Task PasteAsync()
    {
        DataPackageView content = Clipboard.GetContent();
        if (!content.Contains(StandardDataFormats.Text))
        {
            return;
        }

        string text = await content.GetTextAsync();
        Document.Selection.SetText(TextSetOptions.None, text);
        Document.Selection.Collapse(false);
    }

    public void SelectAllText()
    {
        Document.Selection.Expand(TextRangeUnit.Story);
    }

    private async void OnPaste(object sender, TextControlPasteEventArgs e)
    {
        // Paste only plain text, without the fonts, colors or pictures of the source.
        e.Handled = true;
        await PasteAsync();
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!IsKeyDown(VirtualKey.Control))
        {
            return;
        }

        bool shift = IsKeyDown(VirtualKey.Shift);
        if ((e.Key == VirtualKey.Z && shift) || e.Key == VirtualKey.Y)
        {
            e.Handled = true;
            Redo();
        }
        else if (e.Key == VirtualKey.Z)
        {
            e.Handled = true;
            Undo();
        }
    }

    private void Show(EditorState state)
    {
        _isUpdating = true;
        try
        {
            Document.SetText(TextSetOptions.None, state.Text);
            Document.Selection.SetRange(state.SelectionStart, state.SelectionStart + state.SelectionLength);
        }
        finally
        {
            _isUpdating = false;
        }

        _state = ReadState();
        Highlight(_state.Text);
        SqlChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Highlight(string text)
    {
        bool isDark = ActualTheme == ElementTheme.Dark;
        _isUpdating = true;
        Document.BatchDisplayUpdates();
        try
        {
            // Back to the default format, then a color for each token that has one.
            Document.GetRange(0, text.Length).CharacterFormat.SetClone(Document.GetDefaultCharacterFormat());
            foreach (SqlToken token in SqlTokenizer.Tokenize(text))
            {
                if (GetColor(token, text, isDark) is { } color)
                {
                    Document.GetRange(token.Start, token.Start + token.Length).CharacterFormat.ForegroundColor = color;
                }
            }
        }
        finally
        {
            Document.ApplyDisplayUpdates();
            _isUpdating = false;
        }
    }

    private static Color? GetColor(SqlToken token, string text, bool isDark)
    {
        // The colors of the Visual Studio Code default themes, which are readable on both backgrounds.
        return token.Kind switch
        {
            SqlTokenKind.Comment => isDark ? ColorHelper.FromArgb(255, 0x6A, 0x99, 0x55) : ColorHelper.FromArgb(255, 0x00, 0x80, 0x00),
            SqlTokenKind.StringLiteral => isDark ? ColorHelper.FromArgb(255, 0xCE, 0x91, 0x78) : ColorHelper.FromArgb(255, 0xA3, 0x15, 0x15),
            SqlTokenKind.Number => isDark ? ColorHelper.FromArgb(255, 0xB5, 0xCE, 0xA8) : ColorHelper.FromArgb(255, 0x09, 0x86, 0x58),
            SqlTokenKind.Word when SqlKeywords.IsKeyword(text.AsSpan(token.Start, token.Length))
                => isDark ? ColorHelper.FromArgb(255, 0x56, 0x9C, 0xD6) : ColorHelper.FromArgb(255, 0x00, 0x00, 0xFF),
            _ => null,
        };
    }
}