using Glance.Core.Agents;
using Glance.Core.Settings;
using Glance.Mcp;
using Glance.Providers.Sqlite;
using Glance.Providers.SqlServer;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

// glance-mcp.exe: the MCP server that a coding agent starts. It talks MCP on stdin and stdout, so it must write nothing
// else to stdout. It reads the exposed connections from the files of the Glance app and works when the app is closed.
AppPaths paths = new();

// The agent logins for SQL Server are in the Windows Credential Manager. Without it, SQL Server connections are refused.
ICredentialStore? credentials = OperatingSystem.IsWindows() ? new WindowsCredentialStore() : null;
AgentGateway gateway = new(
    new ConnectionStore(paths), [new SqliteProvider(), new SqlServerProvider(credentials)], new AuditLog(paths), AgentLimits.Default, TimeProvider.System);

// 1 process serves 1 agent session over stdio, so 1 id for each process.
string sessionId = Guid.NewGuid().ToString("N");

McpServerOptions options = new()
{
    ServerInfo = new Implementation { Name = "glance", Version = typeof(AgentTools).Assembly.GetName().Version?.ToString(3) ?? "0.0.0" },
    ServerInstructions = """
        Glance gives read-only access to the databases that the user exposed in the Glance app. Call list_connections
        first. Use list_tables, describe_table, sample_rows or get_schema to learn the data, and run_query with a
        purpose for other questions. Glance logs every call for the user.
        """,
    Handlers = new McpServerHandlers
    {
        ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult { Tools = AgentTools.All }),
        CallToolHandler = (request, cancellationToken) => AgentTools.CallAsync(
            gateway,
            new AgentCaller(request.Server.ClientInfo?.Name ?? "unknown", sessionId),
            request.Params!,
            cancellationToken),
    },
};

await using StdioServerTransport transport = new("glance");
await using McpServer server = McpServer.Create(transport, options);
await server.RunAsync();
return 0;