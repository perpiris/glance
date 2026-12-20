using System.Globalization;
using System.Text;
using System.Text.Json;

using Glance.Core.Export;
using Glance.Core.Schema;

namespace Glance.Core.Agents;

/// <summary>
/// Writes the results for agents as JSON text.
/// </summary>
public static class AgentJson
{
    /// <summary>
    /// Writes <c>{"connections":["name", …]}</c>.
    /// </summary>
    public static string WriteConnections(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return Write(writer =>
        {
            writer.WriteStartArray("connections");
            foreach (string name in names)
            {
                writer.WriteStringValue(name);
            }

            writer.WriteEndArray();
        });
    }

    /// <summary>
    /// Writes <c>{"tables":[{"name":…,"schema":…,"kind":"Table"}, …]}</c>. <c>schema</c> is left out for a database
    /// without schemas, for example SQLite.
    /// </summary>
    public static string WriteTables(IReadOnlyList<SchemaObject> objects)
    {
        ArgumentNullException.ThrowIfNull(objects);
        return Write(writer =>
        {
            writer.WriteStartArray("tables");
            foreach (SchemaObject schemaObject in objects)
            {
                writer.WriteStartObject();
                writer.WriteString("name", schemaObject.Name);
                if (schemaObject.Schema is { } schema)
                {
                    writer.WriteString("schema", schema);
                }

                writer.WriteString("kind", schemaObject.Kind.ToString());
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        });
    }

    /// <summary>
    /// Writes 1 table or view in the format of an object of the JSON schema export: name, kind, columns, foreign keys,
    /// indexes and triggers.
    /// </summary>
    public static string WriteTable(SchemaObject schemaObject, ObjectDetails details)
    {
        ArgumentNullException.ThrowIfNull(schemaObject);
        ArgumentNullException.ThrowIfNull(details);
        return JsonSerializer.Serialize(
            new JsonSchemaObject(schemaObject.Name, schemaObject.Schema, schemaObject.Kind, details.Columns, details.ForeignKeys, details.Indexes, details.Triggers),
            SchemaJsonContext.Default.JsonSchemaObject);
    }

    /// <summary>
    /// Writes <c>{"columns":[{"name":…,"type":…}],"rows":[[…]],"rowCount":…,"truncated":…}</c>.
    /// </summary>
    /// <remarks>
    /// Numbers and text keep their JSON type. A BLOB becomes a hex text such as <c>X'0102'</c>, and other values become
    /// text in the invariant culture.
    /// </remarks>
    public static string WriteQueryResult(AgentQueryResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return Write(writer =>
        {
            writer.WriteStartArray("columns");
            foreach (Query.ResultColumn column in result.Columns)
            {
                writer.WriteStartObject();
                writer.WriteString("name", column.Name);
                writer.WriteString("type", column.DataTypeName);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteStartArray("rows");
            foreach (object?[] row in result.Rows)
            {
                writer.WriteStartArray();
                foreach (object? value in row)
                {
                    WriteValue(writer, value);
                }

                writer.WriteEndArray();
            }

            writer.WriteEndArray();
            writer.WriteNumber("rowCount", result.Rows.Count);
            writer.WriteBoolean("truncated", result.IsTruncated);
        });
    }

    private static void WriteValue(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case bool boolean:
                writer.WriteBooleanValue(boolean);
                break;
            case long or int or short or byte:
                writer.WriteNumberValue(Convert.ToInt64(value, CultureInfo.InvariantCulture));
                break;
            case double number when double.IsFinite(number):
                writer.WriteNumberValue(number);
                break;
            case decimal number:
                writer.WriteNumberValue(number);
                break;
            case string text:
                writer.WriteStringValue(text);
                break;
            case byte[] bytes:
                writer.WriteStringValue($"X'{Convert.ToHexString(bytes)}'");
                break;
            default:
                writer.WriteStringValue(Convert.ToString(value, CultureInfo.InvariantCulture));
                break;
        }
    }

    private static string Write(Action<Utf8JsonWriter> writeProperties)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream))
        {
            writer.WriteStartObject();
            writeProperties(writer);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}