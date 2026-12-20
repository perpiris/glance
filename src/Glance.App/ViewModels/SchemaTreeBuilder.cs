using System.Data.Common;

using Glance.Core.Schema;

namespace Glance.App.ViewModels;

/// <summary>
/// Builds the nodes of the schema tree: Tables and Views, then the columns, indexes and triggers of each object.
/// </summary>
public static class SchemaTreeBuilder
{
    /// <param name="schema">The tables and views.</param>
    /// <param name="getDetails">Reads the details of 1 object. Called when the user expands the object.</param>
    public static IReadOnlyList<SchemaNodeViewModel> BuildRoots(DatabaseSchema schema, Func<SchemaObject, Task<ObjectDetails>> getDetails)
    {
        ArgumentNullException.ThrowIfNull(schema);

        SchemaNodeViewModel tables = BuildFolder("Tables", SchemaIcons.Table, schema.Objects.Where(o => o.Kind == SchemaObjectKind.Table), getDetails);
        // The tables show at once, as in the list before the tree.
        tables.IsExpanded = true;
        return [tables, BuildFolder("Views", SchemaIcons.View, schema.Objects.Where(o => o.Kind == SchemaObjectKind.View), getDetails)];
    }

    // Objects with a schema (SQL Server) get a level for each schema below the folder. SQLite has no schemas.
    private static SchemaNodeViewModel BuildFolder(string text, string objectIcon, IEnumerable<SchemaObject> objects, Func<SchemaObject, Task<ObjectDetails>> getDetails)
    {
        List<SchemaObject> list = [.. objects];
        if (list.Any(o => o.Schema is not null))
        {
            List<SchemaNodeViewModel> schemas =
            [
                .. list.GroupBy(o => o.Schema ?? "").Select(g =>
                {
                    List<SchemaNodeViewModel> objectNodes = BuildObjects(g, objectIcon, getDetails);
                    return new SchemaNodeViewModel(g.Key, $"{objectNodes.Count}", objectNodes) { Icon = SchemaIcons.Schema };
                }),
            ];
            return new SchemaNodeViewModel(text, $"{list.Count}", schemas) { Icon = SchemaIcons.Folder };
        }

        List<SchemaNodeViewModel> children = BuildObjects(list, objectIcon, getDetails);
        return new SchemaNodeViewModel(text, $"{children.Count}", children) { Icon = SchemaIcons.Folder };
    }

    private static List<SchemaNodeViewModel> BuildObjects(IEnumerable<SchemaObject> objects, string objectIcon, Func<SchemaObject, Task<ObjectDetails>> getDetails)
    {
        return [.. objects.Select(o => new SchemaNodeViewModel(o.Name, "", () => LoadDetailsAsync(o, getDetails)) { SchemaObject = o, Icon = objectIcon })];
    }

    private static async Task<IReadOnlyList<SchemaNodeViewModel>> LoadDetailsAsync(SchemaObject schemaObject, Func<SchemaObject, Task<ObjectDetails>> getDetails)
    {
        try
        {
            return BuildDetails(await getDetails(schemaObject));
        }
        catch (DbException exception)
        {
            return [new SchemaNodeViewModel("Error", exception.Message, [])];
        }
    }

    private static List<SchemaNodeViewModel> BuildDetails(ObjectDetails details)
    {
        List<SchemaNodeViewModel> columns = [.. details.Columns.Select(c => new SchemaNodeViewModel(c.Name, DescribeColumn(c, details), []) { Icon = c.PrimaryKeyOrdinal > 0 ? SchemaIcons.PrimaryKey : "" })];
        List<SchemaNodeViewModel> nodes = [new SchemaNodeViewModel("Columns", $"{columns.Count}", columns) { Icon = SchemaIcons.Folder }];

        if (details.Indexes.Count > 0)
        {
            nodes.Add(new SchemaNodeViewModel(
                "Indexes",
                $"{details.Indexes.Count}",
                details.Indexes.Select(i => new SchemaNodeViewModel(i.Name, $"{(i.IsUnique ? "unique · " : "")}{string.Join(", ", i.Columns)}", []) { Icon = SchemaIcons.Index }))
            {
                Icon = SchemaIcons.Folder,
            });
        }

        if (details.Triggers.Count > 0)
        {
            nodes.Add(new SchemaNodeViewModel(
                "Triggers",
                $"{details.Triggers.Count}",
                details.Triggers.Select(t => new SchemaNodeViewModel(t, "", []) { Icon = SchemaIcons.Trigger }))
            {
                Icon = SchemaIcons.Folder,
            });
        }

        return nodes;
    }

    private static string DescribeColumn(ColumnInfo column, ObjectDetails details)
    {
        List<string> parts = [];
        if (column.DataType.Length > 0)
        {
            parts.Add(column.DataType);
        }

        if (column.PrimaryKeyOrdinal > 0)
        {
            parts.Add("PK");
        }

        if (!column.IsNullable)
        {
            parts.Add("NOT NULL");
        }

        parts.AddRange(details.GetReferences(column.Name).Select(r => $"FK → {r}"));

        return string.Join(" · ", parts);
    }
}