# 0001: Custom results grid

- **Date:** 2026-12-19

## Context

The results grid is the core of "fast": milestone 1 must scroll 100k+ rows smoothly. WinUI 3 has no built-in data grid. [ADR 0000](0000-solution-structure-and-stack.md#packages) permits only essential packages, and the app targets Native AOT where possible.

## Decision

Glance has its own grid control, `Glance.App/Controls/ResultsGrid`:

- An `ItemsRepeater` with a `StackLayout` shows the rows. It creates UI elements only for the visible rows.
- A custom `IElementFactory` creates 1 horizontal panel of `TextBlock` cells for each row and recycles the panels.
- The header and the rows are in 1 horizontal `ScrollViewer`, so they scroll together. The rows have their own vertical `ScrollViewer`.
- Rows load page by page (500 rows). When a row near the end gets a UI element, the grid asks `QueryResultViewModel` for the next page. `QueryResultReader` in Core keeps the `DbDataReader` open between pages.
- First version: all columns are 180 pixels wide, and the grid is read-only.

Several statements in 1 run, as in SSMS:

- `IDatabaseProvider.SplitBatches` splits the SQL text. The SQLite provider uses SQLite's own `sqlite3_complete`, so a `;` in a string, a comment or a trigger body does not split.
- `QueryRunner` runs the batches in order, each as its own command. It reads all rows of every batch except the last before the next batch runs. Only the last batch pages.
- `ResultsView` shows 1 `ResultsGrid` for each batch that returns rows, one below the other. The grids share the height, and each is at least 200 pixels high.
- If a batch fails, the run stops. The results before it show, and the status line names the failed statement.

## Consequences

- No new package, and no reflection-based binding, so the grid stays AOT-friendly.
- Column resizing, cell selection, copy and keyboard navigation are our work, in later steps.
- The vertical scroll bar is at the right edge of the rows, so with many columns it is out of view until you scroll right.
- While a result is open, its reader keeps a read lock on the database.
- A large result that is not the last in a run is read completely into memory, as in SSMS.

## Alternatives considered

- **Windows Community Toolkit `DataGrid`:** an existing grid, but a new package that is no longer actively developed, and it uses reflection, which can break Native AOT.
- **A plain `ListView` with 1 text line per row:** fast to build, but no real columns, and we would replace it later.
