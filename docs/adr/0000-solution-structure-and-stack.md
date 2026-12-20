# 0000: Solution structure and stack

- **Date:** 2026-12-19
- **Last updated:** 2026-12-19

This ADR is a living document. When the structure, the stack or the build settings change, update this file. Do not write a new ADR for small changes.

## Solution structure

```
Glance.slnx
├─ src/
│  ├─ Glance.App                    WinUI 3 desktop app (views, view models) → Glance.exe
│  ├─ Glance.Core                   shared logic, no UI references
│  ├─ Glance.Mcp                    console app: MCP server for agents (stdio) → glance-mcp.exe
│  ├─ Glance.Providers.Sqlite       Microsoft.Data.Sqlite
│  └─ Glance.Providers.SqlServer    Microsoft.Data.SqlClient
├─ tests/
│  ├─ Glance.Core.Tests
│  └─ Glance.Providers.Tests        shared test kit every provider must pass
├─ samples/chinook.db               sample SQLite database (Chinook, https://github.com/lerocha/chinook-database)
├─ samples/sqlserver/               SQL Server 2025 container (Docker) and the GlanceSample database script
├─ docs/                            plan, brief, ADRs
├─ .github/workflows/build.yml      CI: restore, build, test
└─ global.json                      pins the .NET 10 SDK
```

Rules:

- `Glance.Core` has no UI types and no Windows-only types (no WinUI, no `Windows.*` APIs). A macOS app can then use it later.
- `Glance.Mcp` is a separate executable. The agent starts it. It works when the app is closed.
- `Glance.Core` uses `Microsoft.Data.Sqlite` directly only for `audit.db`, the agent audit log that the app and `glance-mcp.exe` share. The databases of the user always go through a provider.
- `Glance.slnx` lists the files in `docs/` and the root config files as solution items, so Rider shows them. When you add a file to `docs/`, also add it to `Glance.slnx`.

## Stack

| Area | Choice |
|---|---|
| Language / runtime | C# on .NET 10 (LTS), Native AOT where possible. `global.json` pins SDK `10.0.405` (`rollForward: latestFeature`) |
| UI | WinUI 3 (Windows App SDK) |
| MVVM | Hand-written base classes in `Glance.Core/Mvvm`: `ObservableObject`, `RelayCommand`, `AsyncRelayCommand` (cancellable, 1 run at a time) |
| JSON | `System.Text.Json` with source generation |
| SQLite | `Microsoft.Data.Sqlite` |
| SQL Server | `Microsoft.Data.SqlClient` |
| MySQL / MariaDB, PostgreSQL (later) | `MySqlConnector`, `Npgsql` |
| MCP | `ModelContextProtocol.Core` (official C# SDK, the part without the hosting packages) |
| Tests | xUnit v3 (`xunit.v3`) on Microsoft.Testing.Platform, set in `global.json`. No `Microsoft.NET.Test.Sdk` and no `xunit.runner.visualstudio` |
| Package versions | Central package management (`Directory.Packages.props`) |

## Packaging

For development, `Glance.App` is **unpackaged** and **self-contained**:

```xml
<WindowsPackageType>None</WindowsPackageType>
<WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>
```

Reasons:

- The app runs from Rider like a normal `.exe`, with no certificate and no deploy step.
- File paths are real. The app and `glance-mcp.exe` share `%LocalAppData%\Glance` (config and `audit.db`) with no extra work. A packaged app's writes to `%LocalAppData%` go to a private per-app folder that `glance-mcp.exe` cannot see.
- The Windows App SDK runtime ships in the app folder. The user installs nothing extra.
- Glance needs no feature that requires a package identity.

Rules, so that a change to MSIX later stays a project-configuration change:

1. Use no API that needs a package identity, for example `ApplicationData.Current`. Use `Environment.GetFolderPath`.
2. All OS paths go through `IAppPaths`.
3. Shared files stay in `%LocalAppData%\Glance`. When the app is packaged, turn off write virtualization in the manifest (`desktop6:FileSystemWriteVirtualization` with the `unvirtualizedResources` capability). **NOT VERIFIED:** not tested with the Windows App SDK.

Not chosen now:

- **MSIX:** gives a clean install, auto-update and Store or winget, but needs signing and a deploy step for every run. Decide again when we build the installer. A sparse package (identity without moving the files) is another option then.

## Tools

- Development is in Rider. The WinUI build tools (XAML compiler, Windows API projections) come from NuGet, so `dotnet build` and Rider can build the app.
- Visual Studio is optional. Use it as a fallback for WinUI build problems, for the XAML Live Visual Tree, and later for MSIX packaging.
- **VERIFIED:** `dotnet build` builds `Glance.App` (WinUI 3) on this machine with no Visual Studio step, and `Glance.exe` starts and shows its window. A self-contained Windows App SDK app needs a real platform, so `Glance.App.csproj` changes `AnyCPU` to `x64`, and `Glance.slnx` maps the solution platform `Any CPU` to `x64`. For ARM64, build with `-p:Platform=ARM64`.

## Branch rules and CI

The repository is `perpiris/glance` on GitHub. The branch is `master`.

CI ([`.github/workflows/build.yml`](../../.github/workflows/build.yml)) runs on `windows-latest` for each push and pull request to `master`. The job `build` restores, checks the format (`dotnet format --verify-no-changes`), builds (Release) and tests `Glance.slnx`. The SDK comes from `global.json`, so CI and the local build use the same SDK and analyzers.

The ruleset `master` (repository settings → Rules → Rulesets) applies to the default branch:

- Changes go in only through a pull request. 0 approvals are necessary, because 1 person works on the project.
- All review conversations must be resolved before the merge.
- The status check `build` must pass, and the branch must be up to date with `master`.
- Only squash merge is permitted. The history stays linear.
- Force push and branch deletion are blocked.
- Nobody can bypass the ruleset, the repository admin included.

Repository merge settings:

- Squash merge only. Merge commits and rebase merge are off.
- The squash commit uses the PR title and the PR description.
- Head branches are deleted after the merge.
- "Update branch" is on, because the ruleset requires that a branch is up to date with `master`.

## Packages

Use only the packages in the stack table. For everything else, use the .NET base library or write a small class.

A package that a permitted package brings in may be used directly when there is a reason. The SQLite provider calls `sqlite3_complete` from `SQLitePCLRaw`, which comes with `Microsoft.Data.Sqlite`, to split SQL text at the real statement ends. For agent connections it also calls `sqlite3_limit` (0 attached databases, so no `ATTACH` and no `VACUUM INTO`) and `sqlite3_interrupt` (to stop a query at the timeout, because `Microsoft.Data.Sqlite` does not stop a running statement on a cancel).

`Directory.Packages.props` turns on transitive pinning, so a `PackageVersion` also sets the version of a package that another package brings. It pins `Microsoft.Bcl.Cryptography` 10.0.16: `Microsoft.Data.SqlClient` 8.0.0 brings 10.0.15, which has a known vulnerability, and the build fails on that warning. Remove the pin when a newer `Microsoft.Data.SqlClient` brings a fixed version.

The SQL Server provider reads metadata and writes DDL from the `sys.*` views. It does not use SMO (`Microsoft.SqlServer.Management.Smo`): SMO is large, it is not in the stack table, and the `sys.*` views give everything that the provider needs.

Passwords never go to `connections.json`. A SQL Server profile keeps a connection string without the password, and `ICredentialStore` (Core) gives the password when the provider connects. `WindowsCredentialStore` keeps it in the Windows Credential Manager as a generic credential with the target `Glance:{provider}:{data source}`. The app and `glance-mcp.exe` both need it, so it is in Core with `[SupportedOSPlatform("windows")]`: it uses only `advapi32.dll`, no WinUI type and no `Windows.*` API, and a macOS app gives another `ICredentialStore`. It calls `advapi32.dll` with `DllImport`, not `LibraryImport`: `LibraryImport` needs `AllowUnsafeBlocks`, and the 4 functions need no source-generated marshalling.

Agent access to SQL Server uses a separate agent login, because SQL Server has no read-only connection mode. The login and its password are a generic credential with the target `Glance:agent:{provider}:{data source}`, and the exposed profile in `connections.json` stays the profile of the user without a password. `IDatabaseProvider.VerifyReadOnlyAsync` runs before each agent call: for SQL Server it reads the effective permissions of the login (`sys.fn_my_permissions`) on the server, the database, each schema and each user object, and refuses each permission that is not in a list of read permissions. A new permission in a later SQL Server version is refused until it is in the list. For SQLite the method does nothing, because `Mode=ReadOnly` refuses writes.

The SQL Server tests run against the container in `samples/sqlserver`. If no server is available, for example in CI, they are skipped. The environment variable `GLANCE_SQLSERVER` can give another connection string.

`glance-mcp.exe` uses `ModelContextProtocol.Core` and not `ModelContextProtocol`. The full package adds `Microsoft.Extensions.Hosting` and finds tools through attributes and reflection. The server has 2 to 6 tools, so it registers them with plain handlers. This keeps it small and safe for Native AOT.

Reason: many packages exist for small things that are easy to write. Each package is a dependency to update, trust and understand, and some use reflection that breaks Native AOT and trimming.

Not chosen:

- **CommunityToolkit.Mvvm:** small and AOT-safe, but a dependency for about 100 lines of code.
- **ReactiveUI, Prism:** large frameworks with more reflection.

## Strict build

[`Directory.Build.props`](../../Directory.Build.props) applies to every project:

- `TreatWarningsAsErrors` and `MSBuildTreatWarningsAsErrors`: every warning fails the build.
- `EnforceCodeStyleInBuild`: the `IDExxxx` code-style rules run in the build, not only in the IDE.
- `AnalysisLevel` `latest-recommended`: the .NET analyzers (`CAxxxx`) run with the recommended rule set.
- `Nullable` enable, `ImplicitUsings` enable.
- `GenerateDocumentationFile`: `IDE0005` (unnecessary usings) runs in the build only with this setting. `CS1591` (missing XML comment) is off.

In [`.editorconfig`](../../.editorconfig):

- All code-style rules have the severity `warning`.
- `dotnet_diagnostic.*.severity = warning` turns on formatting (`IDE0055`), naming (`IDE1006`), unnecessary usings (`IDE0005`), simplification (`IDE0001`, `IDE0002`, `IDE0004`) and unused private members (`IDE0051`, `IDE0052`).
- Exception: `IDE0058` (unused return value) stays `silent`. Otherwise every call such as `StringBuilder.Append` needs `_ =`.

Consequences:

- Code that does not follow `.editorconfig` does not compile.
- Generated code (XAML `*.g.cs` files) is not checked.
- If a rule is wrong for this project, change it in `.editorconfig`. Use `#pragma warning disable` only with a comment that gives the reason.

Not chosen:

- **`AnalysisMode` `All`:** stricter, but it turns on rules that do not fit a UI app, for example `CA2007` (`ConfigureAwait`) and `CA1303` (localize literals).

- CI runs `dotnet format --verify-no-changes` before the build. It also checks `.editorconfig` rules that the build does not check, for example `insert_final_newline = false`.

**NOT VERIFIED:** `IDE0003` (remove `this.`) did not fail a test build. Check this when there is more code.
