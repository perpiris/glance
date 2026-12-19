# 0001: Custom results grid

- **Date:** 2026-12-19

## Context

The results grid is the core of "fast": milestone 1 must scroll 100k+ rows smoothly. WinUI 3 has no built-in data grid. [ADR 0000](0000-solution-structure-and-stack.md#packages) permits only essential packages, and the app targets Native AOT where possible.

## Decision

Glance has its own grid control, `Glance.App/Controls/ResultsGrid`:

- An `ItemsRepeater` with a `StackLayout` shows the rows. It creates UI elements only for the visible rows.
- A custom `IElementFactory` creates 1 horizontal panel of `TextBlock` cells for each row and recycles the panels.
- The header and the rows are in 1 horizontal `ScrollViewer`, so they scroll together. The rows have their own vertical `ScrollViewer`.
- Rows load page by page (500 rows). When a row near the end gets a UI element, the grid asks `ResultSetViewModel` for the next page. `QueryResultReader` in Core keeps the `DbDataReader` open between pages.
- The grid is read-only. Columns start at 180 pixels wide.
- 1 `ScrollViewer` scrolls the rows in both directions, so the vertical scroll bar is always at the right edge. The header is in a second `ScrollViewer` that follows the horizontal offset of the rows.

Interaction, as in SSMS and Excel:

- Drag the right edge of a column header to change the width (at least 40 pixels). The widths stay until the next run.
- A column of row numbers stays at the left edge. A `TranslateTransform` moves it back by the horizontal offset.
- The selection is 1 rectangle from an anchor cell to the current cell (`GridSelection` in Core). Click selects a cell, Shift+click extends, a click on a row number selects the row, and Ctrl+A selects all loaded rows.
- The arrow keys, Page Up, Page Down, Home and End move the current cell, with Ctrl for the first or last loaded row. Shift extends the selection. The grid scrolls the current cell into view, and the next page loads near the end.
- Ctrl+C copies the selection as tab-separated text (`TabularText` in Core), so a paste into Excel gives 1 value for each cell. Ctrl+Shift+C adds the column names. Values use the regional format, as the grid shows them, and `NULL` is an empty cell.

Several statements in 1 run, as in SSMS:

- `IDatabaseProvider.SplitBatches` splits the SQL text. The SQLite provider uses SQLite's own `sqlite3_complete`, so a `;` in a string, a comment or a trigger body does not split.
- `QueryRunner` runs the batches in order, each as its own command. It reads all rows of every batch except the last before the next batch runs. Only the last batch pages.
- `ResultsView` shows 1 `ResultsGrid` for each batch that returns rows, one below the other. The grids share the height, and each is at least 200 pixels high.
- If a batch fails, the run stops. The results before it show, and the status line names the failed statement.

## Consequences

- No new package, and no reflection-based binding, so the grid stays AOT-friendly.
- Column resizing, selection, copy and keyboard navigation are our own code. The selection and copy logic is in Core, with tests.
- Ctrl+click for several separate ranges is not supported.
- While a result is open, its reader keeps a read lock on the database.
- A large result that is not the last in a run is read completely into memory, as in SSMS.

## Alternatives considered

- **Windows Community Toolkit `DataGrid`:** an existing grid, but a new package that is no longer actively developed, and it uses reflection, which can break Native AOT.
- **A plain `ListView` with 1 text line per row:** fast to build, but no real columns, and we would replace it later.
