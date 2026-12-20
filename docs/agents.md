# Connect a coding agent

`glance-mcp.exe` is an MCP server. A coding agent, for example Claude Code or GitHub Copilot in VS Code, starts it and reads your databases through it. The Glance app does not need to be open.

- Agents see only the databases that you expose in Glance. No database is exposed by default.
- The connection is read-only: the database refuses all writes. For SQL Server, a separate login with only read permissions makes it read-only (see below).
- Glance logs every call in `%LocalAppData%\Glance\audit.db`. **View ▸ Agent activity** shows the log.

## 1. Install the server

Install the server in a fixed folder, not in `bin\Release`. A running agent locks the files of the server, and then a build cannot replace them.

```powershell
dotnet publish src/Glance.Mcp -c Release -r win-x64 --self-contained false -o "$env:LOCALAPPDATA\Glance\mcp"
```

On an ARM64 computer, use `-r win-arm64`.

To update the server, close all agent sessions first, then run the same command again.

## 2. Expose a database

1. In Glance, open the database.
2. Right-click the database in the tree, and choose **Expose to agents**. You can also use **Connection ▸ Expose to agents**.

The tree shows a purple agent icon beside an exposed database.

### SQL Server

SQL Server has no read-only connection mode. Agents connect with a separate login that can only read, and never with your login.

1. On the server, make a login for agents. Add its user to `db_datareader` in the database. Do not give it `db_datawriter`, `db_owner`, `EXECUTE` or any other permission that changes data. `VIEW DEFINITION` is permitted.
2. In Glance, choose **Expose to agents**. Enter the login and its password.
3. Glance checks the permissions of the login on the server. If the login can change data, Glance does not expose the database and shows the permissions that it found.

Glance checks the permissions again before each agent call, so a login that gets a write permission later is blocked. The password of the login is in the Windows Credential Manager. When you stop the agent access, Glance deletes it.

If the database has dynamic data masking and the login has no `UNMASK` permission, agents see only the masked values. The sample database in `samples/sqlserver` has the login `glance_agent` for this.

## 3. Add the server to the agent

### Claude Code

For all your projects:

```powershell
claude mcp add glance --scope user -- "$env:LOCALAPPDATA\Glance\mcp\glance-mcp.exe"
```

For 1 project only, run the command in the project folder with `--scope local`, or put this in `.mcp.json` in the project folder:

```json
{
  "mcpServers": {
    "glance": {
      "command": "C:\\Users\\<you>\\AppData\\Local\\Glance\\mcp\\glance-mcp.exe",
      "args": []
    }
  }
}
```

Check the server with `claude mcp get glance`. The status must be **Connected**.

### VS Code (GitHub Copilot)

Put this in `.vscode/mcp.json` in the project folder:

```json
{
  "servers": {
    "glance": {
      "type": "stdio",
      "command": "C:\\Users\\<you>\\AppData\\Local\\Glance\\mcp\\glance-mcp.exe",
      "args": []
    }
  }
}
```

In both JSON files, replace `<you>` with your Windows user name.

## 4. Use it

Start a new agent session. An agent loads MCP servers only when a session starts. Then ask, for example: "Use glance to find the 3 largest genres in chinook."

| Tool | What it does |
|---|---|
| `list_connections` | The names of the exposed databases. Never the paths. |
| `list_tables` | The tables and views of a database, with the schema for SQL Server. |
| `describe_table` | The columns, foreign keys, indexes and triggers of a table or view. For SQL Server, the agent gives the schema too. |
| `sample_rows` | The first rows of a table or view, 10 by default and at most 500. |
| `get_schema` | The whole schema in 1 call. |
| `run_query` | 1 read-only SQL statement. The agent must give a purpose. At most 500 rows, and the query stops after 30 seconds. |