# 0002: SQL editor

- **Date:** 2026-12-19

## Context

Milestone 3 needs a query editor with syntax highlighting. WinUI 3 has no code editor control. [ADR 0000](0000-solution-structure-and-stack.md#packages) permits only essential packages, and the plan says to avoid WebView2 with Monaco if possible.

## Decision

Glance has its own editor control, `Glance.App/Controls/SqlEditor`, a subclass of `RichEditBox`:

- `SqlTokenizer` in Core splits the text into comments, strings, quoted names, numbers, words and symbols. `SqlKeywords` has the SQLite keyword list.
- After each change of the text, the editor sets the whole text back to the default format and gives each comment, string, number and keyword its color. `BatchDisplayUpdates` keeps the screen still while the colors change. The colors are those of the Visual Studio Code default themes, for the light and the dark theme.
- The colors are character formats, and the `RichEditBox` would record them as undo steps. So the built-in undo is off (`UndoLimit = 0`), and `EditHistory` in Core keeps the steps: Ctrl+Z, Ctrl+Y and Ctrl+Shift+Z. Typed characters join 1 step until a new line, and Backspace in a row is 1 step.
- The editor holds only plain text. A paste inserts only the text, and the formatting keys (for example Ctrl+B) are off.
- Lines end with `\r`, as in the `RichEditBox` document.

## Consequences

- No new package, and the editor is a native control.
- Every change colors all of the text again. This is fast for queries and normal scripts, but can be slow for a script with many thousands of lines. If that is a problem, color only the lines on the screen.
- The undo steps are our code. They have tests in Core, but they can feel different from other editors.
- The context menu of the editor has no Undo, because the built-in undo is off.
- The keyword list is the list of SQLite. When a second provider comes, the list can move to the provider.

## Alternatives considered

- **WebView2 with Monaco:** a full code editor, but it adds a browser engine to the app, and the plan says to avoid it.
- **A transparent `TextBox` over a colored `RichTextBlock`:** keeps the built-in undo, but the 2 controls must stay aligned for scrolling, selection and line wrapping.
- **A fully custom editor control:** full control of drawing and performance, but much more work than this milestone needs.
