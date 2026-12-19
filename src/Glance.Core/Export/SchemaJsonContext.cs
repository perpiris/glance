using System.Text.Json.Serialization;

using Glance.Core.Schema;

namespace Glance.Core.Export;

/// <summary>
/// The shape of the JSON schema export.
/// </summary>
internal sealed record JsonSchema(string Database, IReadOnlyList<JsonSchemaObject> Objects);

internal sealed record JsonSchemaObject(
    string Name,
    SchemaObjectKind Kind,
    IReadOnlyList<ColumnInfo> Columns,
    IReadOnlyList<ForeignKeyInfo> ForeignKeys,
    IReadOnlyList<IndexInfo> Indexes,
    IReadOnlyList<string> Triggers);

/// <summary>
/// Source generation: the serializer code is made at build time, without reflection, so it works with trimming and Native AOT.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(JsonSchema))]
[JsonSerializable(typeof(JsonSchemaObject))]
internal sealed partial class SchemaJsonContext : JsonSerializerContext;