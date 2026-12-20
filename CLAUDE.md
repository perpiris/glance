# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

Glance is a native database client (Windows first: .NET 10 + WinUI 3) with an MCP server that gives coding agents read-only, audited access to data. Read [docs/plan.md](docs/plan.md) for milestones and [docs/adr/0000-solution-structure-and-stack.md](docs/adr/0000-solution-structure-and-stack.md) for the structure, stack and rules.

## Commands

```powershell
dotnet build Glance.slnx
dotnet test --solution Glance.slnx                       # Microsoft.Testing.Platform syntax, not "dotnet test Glance.slnx"
dotnet format Glance.slnx --verify-no-changes            # CI runs this; it also checks rules the build does not
dotnet run --project src/Glance.App                      # starts Glance.exe
```

Single test project, class or method (xUnit v3 on Microsoft.Testing.Platform):

```powershell
dotnet test --project tests/Glance.Core.Tests --filter-class "Glance.Core.Tests.Mvvm.RelayCommandTests"
dotnet test --project tests/Glance.Core.Tests --filter-method "*CancelStopsTheActionWithoutAnException"
```

CI (`.github/workflows/build.yml`, `windows-latest`) runs restore, format check, Release build and tests. A test project with 0 tests fails the run (Microsoft.Testing.Platform exit code 8).

Provider tests in `tests/Glance.Providers.Tests` use `samples/chinook.db`, which the project copies to its output folder. Open it with `isReadOnly: true`. For a database that a test changes, use `:memory:`.

The SQL Server tests in `tests/Glance.Providers.Tests/SqlServer` need the container in `samples/sqlserver` with `GlanceSample` (see its README). Without a server they are skipped, also in CI.

## Strict build

- `Directory.Build.props` sets `TreatWarningsAsErrors`, `EnforceCodeStyleInBuild` and `AnalysisLevel` `latest-recommended`. Every analyzer warning and every `.editorconfig` rule with severity `warning` fails the build.
- Notable `.editorconfig` rules: no `var`, braces always, file-scoped namespaces, block-bodied methods and constructors, private fields `_camelCase`, `insert_final_newline = false` for `.cs` files.
- If a rule does not fit, change `.editorconfig` and record it in ADR 0000. Use `#pragma warning disable` only with a comment that gives the reason.

## Architecture

- `Glance.Core` must have no WinUI types and no `Windows.*` APIs, so a later macOS app can reuse the logic. It holds the hand-written MVVM base classes (`Glance.Core/Mvvm`: `ObservableObject`, `RelayCommand`, `AsyncRelayCommand`), so they are testable from `net10.0` tests.
- Providers (`Glance.Providers.*`) only handle connecting, metadata, DDL, batch splitting and identifier quoting through `IDatabaseProvider` (draft in the plan). Query execution with `DbCommand`/`DbDataReader` is shared in Core.
- `Glance.Mcp` (`glance-mcp.exe`) is a separate executable that the agent starts, also when the app is closed. Agent safety: read-only is enforced at the connection level (for SQLite `Mode=ReadOnly`, for SQL Server a separate agent login whose permissions Glance checks on the server before each call), never by checking the SQL text. Every agent query goes to an audit log, written before the query runs.
- `Glance.App` is unpackaged and self-contained (`WindowsPackageType=None`, `WindowsAppSDKSelfContained=true`). The app and `glance-mcp.exe` share `%LocalAppData%\Glance`. Do not use APIs that need a package identity (for example `ApplicationData.Current`). All OS paths go through `IAppPaths`.
- A self-contained Windows App SDK app needs a real platform: `Glance.slnx` maps `Any CPU` to `x64` for `Glance.App`. For ARM64, build with `-p:Platform=ARM64`.
- Results are always paged, and all I/O is async with `CancellationToken`.

## Packages

Only these packages are permitted: Windows App SDK, `Microsoft.Data.Sqlite`, `Microsoft.Data.SqlClient`, later `MySqlConnector` and `Npgsql`, `ModelContextProtocol`, and `xunit.v3`. Versions are central in `Directory.Packages.props`. For anything else, use the .NET base library or write a small class. Ask the user before adding any other package.

## Workflow

- The branch is `master`. Do not rename it to `main`.
- `master` is protected by a ruleset: changes go in only through a pull request with a squash merge, and the `build` check must pass. Work on a new branch from the fetched `master`.
- Never commit, push or open a PR before the user has reviewed the diff and approved that commit.
- The user is the only contributor. Do not add contributor docs or team process.
- For changes to structure, stack, packages or build, update ADR 0000 (a living document). Write a new ADR only for a large decision. When you add a file to `docs/`, also add it to `Glance.slnx` so Rider shows it.
- `samples/chinook.db` is the sample SQLite database. It has no views and no triggers, and it is too small for the 100k-row tests in milestone 1.
- `samples/sqlserver` has a SQL Server 2025 container (`compose.yaml`, port 14330) and the sample database script `glance-sample.sql`. See its README.
