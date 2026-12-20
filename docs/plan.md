# Glance: Project Plan

*A native SQL client. Windows first (.NET + WinUI 3), macOS later (SwiftUI).*

> **Name:** "Glance" is the working name, used for the solution, namespaces and executables. Before any public release, re-check for clashes: `db-glance` and `sqlite-glance` (Rust database tools), an Android database library, the glanceapp dashboard, and OpenStack Glance.

---

## 1. Vision

A **fast, lightweight, native database client** for developers, plus a **safe gateway that lets coding agents (Claude, Copilot, etc.) read data**, with every agent query audited.

**Positioning:** not an SSMS or DBeaver replacement for DBAs. It's the tool a developer opens instantly to look at data, run queries, export schemas, and give their AI agent controlled read access.

### Goals
- Opens instantly, stays responsive with large result sets
- Full read/write for the human user
- Read-only, audited access for agents via MCP
- Schema and data export (SQL, Markdown, JSON, CSV)
- Multi-database through providers: **SQLite first, SQL Server next**, then MySQL/MariaDB and PostgreSQL
- Core reusable by a future SwiftUI macOS app

### Non-goals (for now)
- DBA tooling (backups, jobs, replication, security admin, profiling)
- Visual query designers
- Cloud sync, accounts, or anything that requires a server we host

---

## 2. Architecture

```
Glance.sln
├─ src/
│  ├─ Glance.App                    WinUI 3 desktop app (views, view models) → Glance.exe
│  ├─ Glance.Core                   shared logic, no UI references
│  ├─ Glance.Mcp                    console app: MCP server for agents (stdio) → glance-mcp.exe
│  ├─ Glance.Providers.Sqlite       Microsoft.Data.Sqlite
│  └─ Glance.Providers.SqlServer    Microsoft.Data.SqlClient (milestone 6)
└─ tests/
   ├─ Glance.Core.Tests
   └─ Glance.Providers.Tests        shared test kit every provider must pass
```

### Key principles
- **Core has no UI or Windows-only types.** No WinUI, no `Windows.*` APIs. This is what makes the Mac app possible later.
- **Plain data models** (records/DTOs) that convert cleanly to JSON.
- **Paged results** ("rows N–M"), never "load everything".
- **Async and cancellable** everywhere (`CancellationToken`).
- **OS paths behind one abstraction** (`IAppPaths`): config, audit log, app data.
- **MCP server is a separate exe**, launched by the agent. Works even when the app is closed.
- **Secrets never in config files.** Use Windows Credential Manager (Keychain on macOS later).

### Provider interface (draft)

```csharp
public interface IDatabaseProvider
{
    string Id { get; }                              // "sqlite", "sqlserver", ...
    ProviderCapabilities Capabilities { get; }      // schemas? multiple result sets? messages?
    DbConnection CreateConnection(ConnectionProfile profile, bool readOnly);
    Task<DatabaseSchema> GetSchemaAsync(DbConnection conn, CancellationToken ct);
    Task<string> GetDdlAsync(DbConnection conn, SchemaObject obj, CancellationToken ct);
    IEnumerable<string> SplitBatches(string script); // SQL Server: split on GO
    string QuoteIdentifier(string name);
}
```

Query execution (`DbCommand` / `DbDataReader`) is shared in Core. Providers only handle connecting, metadata, DDL, batching and quoting.

### Provider differences to keep in mind

| | SQLite | SQL Server |
|---|---|---|
| Driver | Microsoft.Data.Sqlite | Microsoft.Data.SqlClient |
| Schema info | `sqlite_master`, `PRAGMA table_info/index_list/foreign_key_list` | `sys.*` views, `INFORMATION_SCHEMA` |
| DDL export | stored as-is in `sqlite_master.sql` | must generate from `sys.*` (or SMO) |
| Quote names | `"name"` | `[name]` |
| Batches | as-is | split on `GO` |
| Read-only for agents | `Mode=ReadOnly` in connection string | dedicated read-only login (`db_datareader`) |
| Auth | file path | Windows auth, Entra ID, SQL login |

---

## 3. Agent Access (MCP Server)

### Tools
| Tool | Purpose |
|---|---|
| `list_connections` | Names of connections exposed to agents (never connection strings or secrets) |
| `list_tables` | Tables and views |
| `describe_table` | Columns, types, keys, indexes |
| `sample_rows` | First N rows of a table |
| `get_schema` | Whole schema as JSON, in one call |
| `run_query` | Read-only SQL with a **required `purpose`** parameter, row cap and timeout |

### Safety rules
- **Read-only is enforced at the connection level**, never by checking that the SQL starts with `SELECT`.
- Per-connection **"Expose to agents"** switch, **off by default**.
- **Row cap** (default 500) and **query timeout** (default 30s).
- **Column masking** (milestone 6+): hide sensitive columns (emails, IDs, phone numbers) from agents.
- Parameterized queries only; never build SQL by gluing strings together.

### Audit log
Stored in SQLite at `%LocalAppData%\Glance\audit.db` (WAL mode, so the app can read while the MCP server writes).

| Field | Notes |
|---|---|
| `id`, `timestamp`, `duration_ms` | |
| `agent_name`, `session_id` | from the MCP client's identification |
| `connection_name`, `tool` | |
| `sql_text`, `parameters` | exactly what ran |
| `purpose` | the agent's stated reason |
| `rows_returned`, `truncated` | |
| `status`, `error_message` | success / error / timeout / **blocked** |

Rules:
- Write the entry **before** running the query, update it after, so crashes and timeouts are recorded.
- **Log blocked attempts** (writes refused).
- **No result data stored by default**, only row counts. A small result preview is opt-in.
- Agents cannot read or change the log.
- Retention setting (default 90 days).

---

## 4. Milestones

### Milestone 0: Setup
- [x] Tools: Rider; Visual Studio is optional (fallback and MSIX later), see [ADR 0000](adr/0000-solution-structure-and-stack.md)
- [x] Create solution and projects per the layout above
- [x] Unpackaged, self-contained "hello world" WinUI app runs, see [ADR 0000](adr/0000-solution-structure-and-stack.md)
- [x] Hand-written MVVM base classes (`ObservableObject`, `RelayCommand`, `AsyncRelayCommand`) with tests, see [ADR 0000](adr/0000-solution-structure-and-stack.md)
- [x] System.Text.Json source generation (done in milestone 2, with the JSON schema export)
- [x] Strict build: `Directory.Build.props` and `.editorconfig` enforced in build, see [ADR 0000](adr/0000-solution-structure-and-stack.md)
- [x] Sample SQLite database: `samples/chinook.db`
- [x] Git repo, `.gitignore`, README
- [x] `docs/` with plan, brief and ADRs

### Milestone 1: Run queries (SQLite)
- [x] Open a `.db` file and list its tables
- [x] Query editor (plain `TextBox` for now)
- [x] Run with Ctrl+Enter; run only the selection if there is one
- [x] Results grid (virtualized), paged loading
- [x] Status bar: row count, rows affected, duration, errors
- [x] Cancel a running query
- [x] Run several statements: 1 grid for each result set, as in SSMS (see [ADR 0001](adr/0001-custom-results-grid.md))
- [x] Full read/write for the user (INSERT/UPDATE/DELETE/DDL)

**Done when:** you can open the sample database, run any query or command, and scroll 100k+ rows smoothly.

### Milestone 2: Schema tree + export
- [x] Schema tree: tables, views, indexes, triggers; columns with types, keys, nullability
- [x] "Open table" with paging
- [x] Schema export: **SQL (DDL)**, **Markdown docs**, **JSON**
- [x] Data export: CSV, JSON, `INSERT` statements (query results or whole tables)
- [x] Recent files / connections
- [x] Results grid: resizable columns, cell and row selection, copy, keyboard navigation (see [ADR 0001](adr/0001-custom-results-grid.md))

### Milestone 3: Editor and safety
- [x] Syntax-highlighting editor (see [ADR 0002](adr/0002-sql-editor.md))
- [x] Multiple query tabs (1 connection each), query history
- [x] Optional manual-commit mode (Commit / Rollback), and a lock wait of 5 seconds
- [x] Color-coded connections (e.g. red for production)
- [x] Several open databases: 1 root node for each database in the schema tree, as the Object Explorer in SSMS. Each tab belongs to 1 database and shows its name. Opening a file that is already open selects its last tab.

Dropped: a warning before `UPDATE` / `DELETE` without `WHERE`. A dialog for each such run gets clicked away. Manual-commit mode and color-coded connections protect better.

### Milestone 4: UI design
All main parts of the window exist after milestone 3, so the design pass comes here. The Agent Activity view in milestone 5 follows this design.
- [x] Window layout, toolbar and status bar
- [x] Icons and spacing
- [x] Mica background, dark and light theme
- [x] Menu bar (Connection, Edit, View, Query), theme choice, panel cards
- [x] Results grid: lines, header color, yellow NULL cells, rows end at the last column
- [x] Editor: line numbers, a splitter to change its height
- [x] A softer light theme and 1 accent color for both themes
- [x] Autocomplete in the editor: keywords, tables and columns
- [x] A status bar in each query tab: state, message, transaction, database, rows and time
- [x] Format SQL in the editor

### Milestone 5: MCP server + audit log, Agent Activity
- [x] `Glance.Mcp` console project using the official C# MCP SDK (`ModelContextProtocol.Core` 2.5.0, see [ADR 0000](adr/0000-solution-structure-and-stack.md))
- [x] Shared connections config read from Core
- [x] Tools: `list_connections`, `list_tables`, `describe_table`, `sample_rows`, `get_schema`, `run_query`
- [x] Read-only enforced (`Mode=ReadOnly`, and no `ATTACH` or `VACUUM INTO`), row cap, timeout
- [x] Audit log with all fields and rules above, from the first version (retention and the result preview come later)
- [x] "Expose to agents" switch per connection
- [x] Sample MCP config for Claude Code / VS Code, see [agents.md](agents.md)
- [x] **Agent Activity view:** timeline by session; filter by agent, connection, status; highlight blocked/failed; click to open the SQL in a tab (a separate window, View > Agent activity)

**Done when:** a coding agent can explore the sample database, every query appears in `audit.db`, and a write attempt is blocked and logged.

### Milestone 6: SQL Server provider
- [x] `Glance.Providers.SqlServer` with Microsoft.Data.SqlClient
- [x] Connection dialog: SQL login (Windows auth and Entra ID later; Entra ID needs `Microsoft.Data.SqlClient.Extensions.Azure`)
- [x] Credentials stored in Windows Credential Manager
- [x] Schemas level in the tree (`dbo`, ...)
- [ ] `GO` batch splitting, multiple result sets, messages pane (PRINT, rows affected)
- [x] DDL generation from `sys.*` (no SMO, see [ADR 0000](adr/0000-solution-structure-and-stack.md#packages))
- [x] Agent access through a dedicated read-only login (Glance checks the permissions on the server before each call)
- [ ] Column masking for agents (SQL Server dynamic data masking works now: a login without `UNMASK` sees masked values. Masking in Glance itself, also for SQLite, is not done.)
- [ ] Shareable connection profiles (no secrets) for team use
- [ ] Provider test kit passes against a SQL Server container

### Later
- MySQL / MariaDB (MySqlConnector) and PostgreSQL (Npgsql)
- Schema compare + change script
- Relationship diagram
- Generate C# classes from tables
- `EXPLAIN` / query plan view
- Signed installer (MSIX / winget) and auto-update
- **macOS app (SwiftUI)** talking to a bundled .NET "Core host" over JSON-RPC

---

## 5. Tech Stack

| Area | Choice |
|---|---|
| Language / runtime | C# / .NET (latest LTS), Native AOT where possible |
| UI | WinUI 3 (Windows App SDK) |
| MVVM | Hand-written base classes, no library ([ADR 0000](adr/0000-solution-structure-and-stack.md)) |
| JSON | System.Text.Json (source generation, AOT-friendly) |
| SQLite | Microsoft.Data.Sqlite |
| SQL Server | Microsoft.Data.SqlClient |
| MCP | ModelContextProtocol (official C# SDK) |
| Tests | xUnit (or similar) + shared provider test kit |
| Other packages | Only the packages above ([ADR 0000](adr/0000-solution-structure-and-stack.md)) |

---

## 6. Open Decisions

- [x] **Results grid:** custom virtualized grid on `ItemsRepeater`, see [ADR 0001](adr/0001-custom-results-grid.md)
- [ ] **SQL editor control:** which native editor? (TextBox for milestone 1)
- [x] **Packaging:** unpackaged and self-contained for development; decide MSIX again for the installer, see [ADR 0000](adr/0000-solution-structure-and-stack.md)
- [ ] **Public name:** keep "Glance" or pick a variant before release (see clash note at the top)
- [ ] **License / ownership:** open source, personal, or company project? Check employer side-project and IP policy before using it at work.

---

## 7. Risks & Notes

- **WinUI 3 friction:** packaging, a weak XAML designer, Native AOT and trimming issues with reflection-heavy libraries. Get packaging working in milestone 0.
- **Grid performance** is the core of "fast". Expect to spend real time here.
- **Data leaving the company:** anything an agent reads goes to an external AI service. Check company policy before pointing agents at production; start with dev or staging.
- **SQL Server DDL generation** is harder than it looks (constraints, defaults, computed columns, partitions). Start with tables, columns, keys and indexes.

---

## 8. Concepts to Learn Along the Way

| Milestone | Concepts |
|---|---|
| 1 | ADO.NET (`DbConnection`, `DbCommand`, `DbDataReader`), async/cancellation, MVVM, UI virtualization |
| 2 | Database metadata catalogs (`sqlite_master`, `PRAGMA`) |
| 3 | Transactions (commit/rollback) |
| 5 | MCP protocol, read-only connections, SQLite locking/WAL, parameterized queries |
| 6 | SQL Server `sys.*` views, logins and permissions, batches, multiple result sets |
