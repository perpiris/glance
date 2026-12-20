using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.Json;

using Glance.Core.Providers;
using Glance.Core.Schema;

namespace Glance.Core.Export;

/// <summary>
/// Reads the whole schema of a database and writes it as SQL (DDL), Markdown or JSON.
/// </summary>
public static class SchemaExport
{
    /// <summary>
    /// Reads every table and view, tables first, so that a view comes after the tables it uses. A table comes after the
    /// tables that its foreign keys refer to, so the SQL export runs on SQL Server, which needs the referred table first.
    /// </summary>
    public static async Task<IReadOnlyList<ExportedObject>> ReadAsync(IDatabaseProvider provider, DbConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);

        DatabaseSchema schema = await provider.GetSchemaAsync(connection, cancellationToken);
        List<ExportedObject> tables = [];
        List<ExportedObject> views = [];
        foreach (SchemaObject schemaObject in schema.Objects)
        {
            ObjectDetails details = await provider.GetObjectDetailsAsync(connection, schemaObject, cancellationToken);
            string ddl = await provider.GetDdlAsync(connection, schemaObject, cancellationToken);
            (schemaObject.Kind == SchemaObjectKind.Table ? tables : views).Add(new ExportedObject(schemaObject, details, ddl));
        }

        return [.. OrderByForeignKeys(tables), .. views];
    }

    /// <summary>
    /// Puts each table after the tables that it refers to, and keeps the order of the schema where it can. A table that
    /// refers to itself, or tables that refer to each other, keep the order of the schema.
    /// </summary>
    private static List<ExportedObject> OrderByForeignKeys(List<ExportedObject> tables)
    {
        // ForeignKeyInfo.ReferencedTable has the schema if the database has schemas, for example "sales.Orders".
        Dictionary<string, ExportedObject> byName = new(StringComparer.OrdinalIgnoreCase);
        foreach (ExportedObject table in tables)
        {
            byName.TryAdd(NameOf(table.SchemaObject), table);
        }

        List<ExportedObject> ordered = [];
        HashSet<ExportedObject> visited = [];
        foreach (ExportedObject table in tables)
        {
            Visit(table);
        }

        return ordered;

        void Visit(ExportedObject table)
        {
            // The table is marked before its references, so a cycle ends here.
            if (!visited.Add(table))
            {
                return;
            }

            foreach (ForeignKeyInfo foreignKey in table.Details.ForeignKeys)
            {
                if (byName.TryGetValue(foreignKey.ReferencedTable, out ExportedObject? referenced))
                {
                    Visit(referenced);
                }
            }

            ordered.Add(table);
        }
    }

    private static string NameOf(SchemaObject schemaObject)
    {
        return schemaObject.Schema is { } schema ? $"{schema}.{schemaObject.Name}" : schemaObject.Name;
    }

    /// <summary>
    /// Writes 1 SQL script that creates all objects.
    /// </summary>
    public static string ToSql(string database, IReadOnlyList<ExportedObject> objects)
    {
        ArgumentNullException.ThrowIfNull(objects);

        StringBuilder sql = new();
        sql.AppendLine(CultureInfo.InvariantCulture, $"-- Schema of {database}, exported by Glance");
        foreach (ExportedObject exported in objects)
        {
            sql.AppendLine();
            sql.AppendLine(exported.Ddl);
        }

        return sql.ToString();
    }

    /// <summary>
    /// Writes a Markdown document with 1 section for each table and view.
    /// </summary>
    public static string ToMarkdown(string database, IReadOnlyList<ExportedObject> objects)
    {
        ArgumentNullException.ThrowIfNull(objects);

        StringBuilder markdown = new();
        markdown.AppendLine(CultureInfo.InvariantCulture, $"# Schema of {Escape(database)}");
        AppendMarkdownSection(markdown, "Tables", objects.Where(o => o.SchemaObject.Kind == SchemaObjectKind.Table));
        AppendMarkdownSection(markdown, "Views", objects.Where(o => o.SchemaObject.Kind == SchemaObjectKind.View));
        return markdown.ToString();
    }

    /// <summary>
    /// Writes the schema as indented JSON. The DDL is not part of it.
    /// </summary>
    public static string ToJson(string database, IReadOnlyList<ExportedObject> objects)
    {
        ArgumentNullException.ThrowIfNull(objects);

        JsonSchema schema = new(
            database,
            [.. objects.Select(o => new JsonSchemaObject(
                o.SchemaObject.Name, o.SchemaObject.Schema, o.SchemaObject.Kind, o.Details.Columns, o.Details.ForeignKeys, o.Details.Indexes, o.Details.Triggers))]);
        return JsonSerializer.Serialize(schema, SchemaJsonContext.Default.JsonSchema);
    }

    private static void AppendMarkdownSection(StringBuilder markdown, string title, IEnumerable<ExportedObject> objects)
    {
        List<ExportedObject> list = [.. objects];
        if (list.Count == 0)
        {
            return;
        }

        markdown.AppendLine();
        markdown.AppendLine(CultureInfo.InvariantCulture, $"## {title}");
        foreach (ExportedObject exported in list)
        {
            AppendMarkdownObject(markdown, exported);
        }
    }

    private static void AppendMarkdownObject(StringBuilder markdown, ExportedObject exported)
    {
        markdown.AppendLine();
        markdown.AppendLine(CultureInfo.InvariantCulture, $"### {Escape(exported.SchemaObject.Name)}");
        markdown.AppendLine();
        markdown.AppendLine("| Column | Type | Nullable | Key |");
        markdown.AppendLine("|---|---|---|---|");
        foreach (ColumnInfo column in exported.Details.Columns)
        {
            List<string> keys = [];
            if (column.PrimaryKeyOrdinal > 0)
            {
                keys.Add("PK");
            }

            keys.AddRange(exported.Details.GetReferences(column.Name).Select(r => $"FK → {r}"));
            markdown.AppendLine(
                CultureInfo.InvariantCulture,
                $"| {Escape(column.Name)} | {Escape(column.DataType)} | {(column.IsNullable ? "yes" : "no")} | {Escape(string.Join(", ", keys))} |");
        }

        if (exported.Details.Indexes.Count > 0)
        {
            markdown.AppendLine();
            markdown.AppendLine("Indexes:");
            markdown.AppendLine();
            foreach (IndexInfo index in exported.Details.Indexes)
            {
                string unique = index.IsUnique ? ", unique" : "";
                markdown.AppendLine(CultureInfo.InvariantCulture, $"- {Escape(index.Name)} ({Escape(string.Join(", ", index.Columns))}){unique}");
            }
        }

        if (exported.Details.Triggers.Count > 0)
        {
            markdown.AppendLine();
            markdown.AppendLine(CultureInfo.InvariantCulture, $"Triggers: {Escape(string.Join(", ", exported.Details.Triggers))}");
        }
    }

    /// <summary>
    /// Makes a name safe in Markdown text and in a table cell.
    /// </summary>
    private static string Escape(string text)
    {
        StringBuilder escaped = new(text.Length);
        foreach (char c in text)
        {
            if (c is '\\' or '|' or '*' or '_' or '`' or '[' or ']' or '<')
            {
                escaped.Append('\\');
            }

            escaped.Append(c);
        }

        return escaped.ToString();
    }
}