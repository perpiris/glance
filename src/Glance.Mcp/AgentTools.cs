using System.Text.Json;

using Glance.Core.Agents;
using Glance.Core.Schema;

using ModelContextProtocol.Protocol;

namespace Glance.Mcp;

/// <summary>
/// The MCP tools of Glance. Each tool calls <see cref="AgentGateway"/>, which writes the audit log.
/// </summary>
internal static class AgentTools
{
    private const string ConnectionProperty = """
        "connection": { "type": "string", "description": "A name from list_connections." }
        """;

    private const string TableProperty = """
        "table": { "type": "string", "description": "A table or view name from list_tables, without the schema." },
        "schema": { "type": "string", "description": "The schema of the table from list_tables, for example dbo. Leave it out if list_tables gives no schema, as for SQLite." }
        """;

    public static IList<Tool> All { get; } =
    [
        CreateTool(
            AgentGateway.ListConnectionsTool,
            "List connections",
            "Returns the names of the databases that the user lets agents read. Use a name in the other tools.",
            """{"type":"object","properties":{}}"""),
        CreateTool(
            AgentGateway.ListTablesTool,
            "List tables",
            "Returns the tables and views of a database, with their kind, and their schema if the database has schemas.",
            $$"""{"type":"object","properties":{ {{ConnectionProperty}} },"required":["connection"]}"""),
        CreateTool(
            AgentGateway.DescribeTableTool,
            "Describe a table",
            "Returns the columns (name, type, nullable, primary key position), foreign keys, indexes and triggers of a table or view.",
            $$"""{"type":"object","properties":{ {{ConnectionProperty}}, {{TableProperty}} },"required":["connection","table"]}"""),
        CreateTool(
            AgentGateway.SampleRowsTool,
            "Sample rows",
            $"Returns the first rows of a table or view as JSON: columns, rows, rowCount and truncated. The default is {AgentGateway.DefaultSampleRows} rows.",
            $$"""
            {
              "type": "object",
              "properties": {
                {{ConnectionProperty}},
                {{TableProperty}},
                "count": { "type": "integer", "minimum": 1, "maximum": 500, "description": "The number of rows, from 1 to 500." }
              },
              "required": ["connection", "table"]
            }
            """),
        CreateTool(
            AgentGateway.GetSchemaTool,
            "Get the schema",
            "Returns the whole schema of a database in 1 call: every table and view with its columns, foreign keys, indexes and triggers.",
            $$"""{"type":"object","properties":{ {{ConnectionProperty}} },"required":["connection"]}"""),
        CreateTool(
            AgentGateway.RunQueryTool,
            "Run a read-only query",
            """
            Runs 1 SQL statement on a read-only connection and returns the rows as JSON: columns, rows, rowCount and
            truncated. The database refuses all writes. The result has at most 500 rows, and a query stops after
            30 seconds. BLOB values are hex text such as X'0102'. Glance logs each call with its purpose.
            """,
            $$"""
            {
              "type": "object",
              "properties": {
                {{ConnectionProperty}},
                "sql": { "type": "string", "description": "1 SQL statement in the dialect of the database, for example SQLite or T-SQL for SQL Server." },
                "purpose": { "type": "string", "description": "Why you run this query, in 1 sentence. The user reads it in the audit log." }
              },
              "required": ["connection", "sql", "purpose"]
            }
            """),
    ];

    public static async ValueTask<CallToolResult> CallAsync(
        AgentGateway gateway, AgentCaller caller, CallToolRequestParams request, CancellationToken cancellationToken)
    {
        try
        {
            string json = request.Name switch
            {
                AgentGateway.ListConnectionsTool => AgentJson.WriteConnections(await gateway.ListConnectionsAsync(caller, cancellationToken)),
                AgentGateway.ListTablesTool => AgentJson.WriteTables(
                    await gateway.ListTablesAsync(caller, GetString(request, "connection"), cancellationToken)),
                AgentGateway.DescribeTableTool => await DescribeTableAsync(gateway, caller, request, cancellationToken),
                AgentGateway.SampleRowsTool => AgentJson.WriteQueryResult(await gateway.SampleRowsAsync(
                    caller,
                    GetString(request, "connection"),
                    GetString(request, "schema"),
                    GetString(request, "table"),
                    GetCount(request),
                    cancellationToken)),
                AgentGateway.GetSchemaTool => await gateway.GetSchemaAsync(caller, GetString(request, "connection"), cancellationToken),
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

    private static async Task<string> DescribeTableAsync(
        AgentGateway gateway, AgentCaller caller, CallToolRequestParams request, CancellationToken cancellationToken)
    {
        (SchemaObject table, ObjectDetails details) = await gateway.DescribeTableAsync(
            caller, GetString(request, "connection"), GetString(request, "schema"), GetString(request, "table"), cancellationToken);
        return AgentJson.WriteTable(table, details);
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

    /// <summary>
    /// Returns the count of sample_rows: the default if the agent did not send it, and 0 if it is not a whole number,
    /// so the gateway reports it.
    /// </summary>
    private static int GetCount(CallToolRequestParams request)
    {
        return request.Arguments is null || !request.Arguments.TryGetValue("count", out JsonElement value)
            ? AgentGateway.DefaultSampleRows
            : value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int count) ? count : 0;
    }

    private static Tool CreateTool(string name, string title, string description, string inputSchema)
    {
        using JsonDocument schema = JsonDocument.Parse(inputSchema);
        return new Tool
        {
            Name = name,
            Title = title,
            Description = description,
            InputSchema = schema.RootElement.Clone(),
            Annotations = new ToolAnnotations { ReadOnlyHint = true, OpenWorldHint = false },
        };
    }
}