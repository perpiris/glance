# Glance: Brief

*One page. For the full plan, read [plan.md](plan.md).*

## What it is

Glance is a fast, native database client for developers. It also gives coding agents (Claude, Copilot and others) safe, read-only access to data through an MCP server. Every agent query goes into an audit log.

## Who it is for

Developers who want to look at data, run queries and export schemas without a heavy tool. It is not a DBA tool and does not replace SSMS or DBeaver.

## What it does

- Opens instantly and stays responsive with large result sets.
- Gives the user full read and write access.
- Gives agents read-only access, with a row cap, a timeout and an audit log.
- Exports schemas and data as SQL, Markdown, JSON and CSV.
- Supports SQLite first, then SQL Server, then MySQL/MariaDB and PostgreSQL.

## How it is built

- C# on .NET 10 (LTS), with WinUI 3 for the Windows app.
- `Glance.Core` has no UI and no Windows-only types, so a macOS (SwiftUI) app can use it later.
- `glance-mcp.exe` is a separate MCP server that the agent starts. It works when the app is closed.
- Only essential packages: database drivers, the MCP SDK, the Windows App SDK and a test framework ([ADR 0000](adr/0000-solution-structure-and-stack.md)).
- A strict build: every warning, including every `.editorconfig` rule, fails the build ([ADR 0000](adr/0000-solution-structure-and-stack.md)).

## Safety rules for agents

- The connection enforces read-only access. Glance never checks only that the SQL starts with `SELECT`.
- Each connection has an "Expose to agents" switch. It is off by default.
- The audit log records every query, including blocked attempts. It does not store result data by default.
- Secrets are never in config files. They go in Windows Credential Manager.

## Not in scope (for now)

DBA tools, visual query designers, cloud sync and accounts.

## Current status

Milestones 1 (run queries on SQLite), 2 (schema tree and export), 3 (editor and safety), 4 (UI design) and 5 (MCP server and audit log) are done. Next: milestone 6 (SQL Server). See [plan.md](plan.md#4-milestones).
