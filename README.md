# Glance

A fast, native database client for developers. Glance also gives coding agents safe, read-only access to data through an MCP server, and records every agent query in an audit log.

Windows first (.NET 10 + WinUI 3). macOS later.

**Status:** Milestone 0 (setup). See [docs/plan.md](docs/plan.md).

## Requirements

- Windows 10 version 1809 or later, x64 or ARM64
- .NET SDK 10.0.405 or a later 10.0 feature band (set in [`global.json`](global.json))
- Rider or Visual Studio (optional, see [ADR 0000](docs/adr/0000-solution-structure-and-stack.md#tools))

## Build and test

```powershell
dotnet build Glance.slnx
dotnet test --solution Glance.slnx
dotnet format Glance.slnx --verify-no-changes
```

The build is strict: every warning and every `.editorconfig` rule fails the build. CI runs the same 3 commands for each pull request.

## Run

```powershell
dotnet run --project src/Glance.App
```

`samples/chinook.db` is a sample SQLite database (the [Chinook](https://github.com/lerocha/chinook-database) database) for development and tests.

## Projects

| Project | Purpose |
|---|---|
| `src/Glance.App` | WinUI 3 desktop app, `Glance.exe` |
| `src/Glance.Core` | Shared logic with no UI types, including the MVVM base classes |
| `src/Glance.Mcp` | MCP server for agents, `glance-mcp.exe` |
| `src/Glance.Providers.Sqlite` | SQLite provider |
| `tests/` | xUnit v3 tests on Microsoft.Testing.Platform |

## Docs

- [Brief](docs/brief.md): 1 page about the project
- [Plan](docs/plan.md): vision, architecture and milestones
- [ADRs](docs/adr/README.md): decisions. [ADR 0000](docs/adr/0000-solution-structure-and-stack.md) holds the structure, the stack and the rules.

## Contributing

Changes go to `master` only through a pull request with a squash merge, and the `build` check must pass.
