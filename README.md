# Glance

[![build](https://github.com/perpiris/glance/actions/workflows/build.yml/badge.svg?branch=master)](https://github.com/perpiris/glance/actions/workflows/build.yml)
[![.NET 10 LTS](https://img.shields.io/badge/.NET-10%20LTS-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/download/dotnet/10.0)

A fast, native database client for developers. Glance also gives coding agents safe, read-only access to data through an MCP server, and records every agent query in an audit log.

Windows first (.NET 10 + WinUI 3). macOS later.

**Status:** Milestones 1 (run queries on SQLite), 2 (schema tree and export), 3 (editor and safety), 4 (UI design) and 5 (MCP server and audit log) are done. Next: milestone 6 (SQL Server). See [docs/plan.md](docs/plan.md).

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

## Connect a coding agent

See [docs/agents.md](docs/agents.md): install `glance-mcp.exe`, expose a database, and add the server to Claude Code or VS Code.
