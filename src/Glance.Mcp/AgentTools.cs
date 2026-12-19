using System.Text.Json;

using Glance.Core.Agents;

using ModelContextProtocol.Protocol;

namespace Glance.Mcp;

/// <summary>
/// The MCP tools of Glance. Each tool calls <see cref="AgentGateway"/>, which writes the audit log.
/// </summary>
internal static class AgentTools
{
    public static IList<Tool> All { get; } =
    [
        new Tool
        {
            Name = AgentGateway.ListConnectionsTool,
            Title = "List connections",
            Description = "Returns the names of the databases that the user lets agents read. Use a name in run_query.",
            InputSchema = Schema("""{"type":"object","properties":{}}"""),
            Annotations = new ToolAnnotations { ReadOnlyHint = true, OpenWorldHint = false },
        },
        new Tool
        {
            Name = AgentGateway.RunQueryTool,
            Title = "Run a read-only query",
            Description = """
                Runs 1 SQL statement on a read-only connection and returns the rows as JSON: columns, rows, rowCount and
                truncated. The database refuses all writes. The result has at most 500 rows, and a query stops after
                30 seconds. BLOB values are hex text such as X'0102'. Glance logs each call with its purpose.
                """,
            InputSchema = Schema("""
                {
                  "type": "object",
                  "properties": {
                    "connection": { "type": "string", "description": "A name from list_connections." },
                    "sql": { "type": "string", "description": "1 SQL statement in the dialect of the database, for example SQLite." },
                    "purpose": { "type": "string", "description": "Why you run this query, in 1 sentence. The user reads it in the audit log." }
                  },
                  "required": ["connection", "sql", "purpose"]
                }
                """),
            Annotations = new ToolAnnotations { ReadOnlyHint = true, OpenWorldHint = false },
        },
    ];

    public static async ValueTask<CallToolResult> CallAsync(
        AgentGateway gateway, AgentCaller caller, CallToolRequestParams request, CancellationToken cancellationToken)
    {
        try
        {
            string json = request.Name switch
            {
                AgentGateway.ListConnectionsTool => AgentJson.WriteConnections(await gateway.ListConnectionsAsync(caller, cancellationToken)),
                AgentGateway.RunQueryTool => AgentJson.WriteQueryResult(await gateway.RunQueryAsync(
                    caller,
                    GetString(request, "connection"),
                    GetString(request, "sql"),
                    GetString(request, "purpose"),
                    cancellationToken)),
                _ => throw new AgentException($"Glance has no tool with the name '{request.Name}'."),
            };
            return new CallToolResult { Content = [new TextContentBlock { Text = json }] };
        }
        catch (AgentException exception)
        {
            return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = exception.Message }] };
        }
    }

    /// <summary>
    /// Returns a text argument, or an empty text if the agent did not send it. The gateway reports an empty value.
    /// </summary>
    private static string GetString(CallToolRequestParams request, string name)
    {
        return request.Arguments is not null && request.Arguments.TryGetValue(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";
    }

    private static JsonElement Schema(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}