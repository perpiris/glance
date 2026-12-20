using System.Data.Common;

namespace Glance.Providers.SqlServer;

/// <summary>
/// The catalog data of 1 table or view, read from the <c>sys.*</c> views in 1 command.
/// The object details and the DDL both come from it.
/// </summary>
/// <remarks><c>ObjectType</c>: <c>U</c> for a table, <c>V</c> for a view, or <see langword="null"/> if the object does not exist.</remarks>
/// <remarks><c>Definition</c>: The <c>CREATE VIEW</c> text of a view. <see langword="null"/> for a table.</remarks>
/// <remarks><c>HistoryTable</c>: The history table of a system-versioned temporal table, with the schema and quoted.</remarks>
/// <remarks><c>HistoryOf</c>: For a history table, its system-versioned table, with the schema and quoted.</remarks>
internal sealed record SqlServerCatalog(
    string Schema,
    string Name,
    string? ObjectType,
    string? Definition,
    string? HistoryTable,
    string? HistoryOf,
    IReadOnlyList<CatalogColumn> Columns,
    IReadOnlyList<CatalogForeignKey> ForeignKeys,
    IReadOnlyList<CatalogIndex> Indexes,
    IReadOnlyList<CatalogCheck> Checks,
    IReadOnlyList<CatalogTrigger> Triggers)
{
    // The name goes to OBJECT_ID as a parameter and QUOTENAME quotes it on the server, so a name is never put into the SQL text.
    private const string Sql = """
        DECLARE @id int = OBJECT_ID(QUOTENAME(@schema) + N'.' + QUOTENAME(@name));

        SELECT RTRIM(o.type), OBJECT_DEFINITION(o.object_id), QUOTENAME(SCHEMA_NAME(h.schema_id)) + N'.' + QUOTENAME(h.name),
               (SELECT QUOTENAME(SCHEMA_NAME(p.schema_id)) + N'.' + QUOTENAME(p.name) FROM sys.tables AS p WHERE p.history_table_id = o.object_id)
        FROM sys.objects AS o
        LEFT JOIN sys.tables AS t ON t.object_id = o.object_id
        LEFT JOIN sys.objects AS h ON h.object_id = t.history_table_id AND t.temporal_type = 2
        WHERE o.object_id = @id AND o.type IN ('U', 'V');

        SELECT c.name, t.name, SCHEMA_NAME(t.schema_id), t.is_user_defined, CAST(c.max_length AS int), CAST(c.precision AS int),
               CAST(c.scale AS int), c.is_nullable, CONVERT(nvarchar(40), ic.seed_value), CONVERT(nvarchar(40), ic.increment_value),
               cc.definition, ISNULL(cc.is_persisted, CAST(0 AS bit)), c.is_sparse, c.is_rowguidcol, CAST(c.generated_always_type AS int),
               c.is_hidden, dc.name, dc.definition, mc.masking_function, CAST(ISNULL(pk.key_ordinal, 0) AS int)
        FROM sys.columns AS c
        JOIN sys.types AS t ON t.user_type_id = c.user_type_id
        LEFT JOIN sys.identity_columns AS ic ON ic.object_id = c.object_id AND ic.column_id = c.column_id
        LEFT JOIN sys.computed_columns AS cc ON cc.object_id = c.object_id AND cc.column_id = c.column_id
        LEFT JOIN sys.default_constraints AS dc ON dc.parent_object_id = c.object_id AND dc.parent_column_id = c.column_id
        LEFT JOIN sys.masked_columns AS mc ON mc.object_id = c.object_id AND mc.column_id = c.column_id
        LEFT JOIN sys.indexes AS pki ON pki.object_id = c.object_id AND pki.is_primary_key = 1
        LEFT JOIN sys.index_columns AS pk ON pk.object_id = pki.object_id AND pk.index_id = pki.index_id AND pk.column_id = c.column_id
        WHERE c.object_id = @id
        ORDER BY c.column_id;

        SELECT fk.name, COL_NAME(fkc.parent_object_id, fkc.parent_column_id), SCHEMA_NAME(r.schema_id), r.name,
               COL_NAME(fkc.referenced_object_id, fkc.referenced_column_id), fk.delete_referential_action_desc, fk.update_referential_action_desc
        FROM sys.foreign_keys AS fk
        JOIN sys.foreign_key_columns AS fkc ON fkc.constraint_object_id = fk.object_id
        JOIN sys.objects AS r ON r.object_id = fk.referenced_object_id
        WHERE fk.parent_object_id = @id
        ORDER BY fk.name, fkc.constraint_column_id;

        SELECT i.name, i.type_desc, i.is_unique, i.is_primary_key, i.is_unique_constraint, i.filter_definition,
               COL_NAME(ic.object_id, ic.column_id), ISNULL(ic.is_descending_key, CAST(0 AS bit)), ISNULL(ic.is_included_column, CAST(0 AS bit))
        FROM sys.indexes AS i
        LEFT JOIN sys.index_columns AS ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
        WHERE i.object_id = @id AND i.type IN (1, 2, 5, 6) AND i.is_hypothetical = 0
        ORDER BY i.name, ic.is_included_column, ic.key_ordinal, ic.index_column_id;

        SELECT name, definition FROM sys.check_constraints WHERE parent_object_id = @id ORDER BY name;

        SELECT name, OBJECT_DEFINITION(object_id) FROM sys.triggers WHERE parent_id = @id ORDER BY name;
        """;

    public static async Task<SqlServerCatalog> ReadAsync(DbConnection connection, string schema, string name, CancellationToken cancellationToken)
    {
        await using DbCommand command = connection.CreateCommand();
        command.CommandText = Sql;
        AddParameter(command, "@schema", schema);
        AddParameter(command, "@name", name);
        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);

        string? objectType = null;
        string? definition = null;
        string? historyTable = null;
        string? historyOf = null;
        if (await reader.ReadAsync(cancellationToken))
        {
            objectType = reader.GetString(0);
            definition = GetString(reader, 1);
            historyTable = GetString(reader, 2);
            historyOf = GetString(reader, 3);
        }

        IReadOnlyList<CatalogColumn> columns = await ReadColumnsAsync(reader, cancellationToken);
        IReadOnlyList<CatalogForeignKey> foreignKeys = await ReadForeignKeysAsync(reader, cancellationToken);
        IReadOnlyList<CatalogIndex> indexes = await ReadIndexesAsync(reader, cancellationToken);
        IReadOnlyList<CatalogCheck> checks = await ReadPairsAsync(reader, (n, d) => new CatalogCheck(n, d), cancellationToken);
        IReadOnlyList<CatalogTrigger> triggers = await ReadPairsAsync(reader, (n, d) => new CatalogTrigger(n, d), cancellationToken);
        return new SqlServerCatalog(schema, name, objectType, definition, historyTable, historyOf, columns, foreignKeys, indexes, checks, triggers);
    }

    private static async Task<IReadOnlyList<CatalogColumn>> ReadColumnsAsync(DbDataReader reader, CancellationToken cancellationToken)
    {
        await reader.NextResultAsync(cancellationToken);
        List<CatalogColumn> columns = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(new CatalogColumn(
                Name: reader.GetString(0),
                Type: new CatalogType(reader.GetString(1), reader.GetString(2), reader.GetBoolean(3), reader.GetInt32(4), reader.GetInt32(5), reader.GetInt32(6)),
                IsNullable: reader.GetBoolean(7),
                IdentitySeed: GetString(reader, 8),
                IdentityIncrement: GetString(reader, 9),
                ComputedDefinition: GetString(reader, 10),
                IsPersisted: reader.GetBoolean(11),
                IsSparse: reader.GetBoolean(12),
                IsRowGuid: reader.GetBoolean(13),
                GeneratedAlwaysType: reader.GetInt32(14),
                IsHidden: reader.GetBoolean(15),
                DefaultName: GetString(reader, 16),
                DefaultDefinition: GetString(reader, 17),
                MaskingFunction: GetString(reader, 18),
                PrimaryKeyOrdinal: reader.GetInt32(19)));
        }

        return columns;
    }

    private static async Task<IReadOnlyList<CatalogForeignKey>> ReadForeignKeysAsync(DbDataReader reader, CancellationToken cancellationToken)
    {
        await reader.NextResultAsync(cancellationToken);
        List<CatalogForeignKey> foreignKeys = [];
        List<string> columns = [];
        List<string> referencedColumns = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            string name = reader.GetString(0);
            if (foreignKeys.Count == 0 || foreignKeys[^1].Name != name)
            {
                columns = [];
                referencedColumns = [];
                foreignKeys.Add(new CatalogForeignKey(
                    name, columns, reader.GetString(2), reader.GetString(3), referencedColumns, reader.GetString(5), reader.GetString(6)));
            }

            columns.Add(reader.GetString(1));
            referencedColumns.Add(reader.GetString(4));
        }

        return foreignKeys;
    }

    private static async Task<IReadOnlyList<CatalogIndex>> ReadIndexesAsync(DbDataReader reader, CancellationToken cancellationToken)
    {
        await reader.NextResultAsync(cancellationToken);
        List<CatalogIndex> indexes = [];
        List<CatalogIndexKey> keys = [];
        List<string> included = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            string name = reader.GetString(0);
            string typeDesc = reader.GetString(1);
            if (indexes.Count == 0 || indexes[^1].Name != name)
            {
                keys = [];
                included = [];
                indexes.Add(new CatalogIndex(
                    name, typeDesc, reader.GetBoolean(2), reader.GetBoolean(3), reader.GetBoolean(4), GetString(reader, 5), keys, included));
            }

            // A clustered columnstore index has no index columns. A nonclustered columnstore index lists its columns as
            // included columns, but they are the columns of the index.
            if (!reader.IsDBNull(6))
            {
                if (reader.GetBoolean(8) && !typeDesc.Contains("COLUMNSTORE", StringComparison.Ordinal))
                {
                    included.Add(reader.GetString(6));
                }
                else
                {
                    keys.Add(new CatalogIndexKey(reader.GetString(6), reader.GetBoolean(7)));
                }
            }
        }

        return indexes;
    }

    private static async Task<IReadOnlyList<T>> ReadPairsAsync<T>(DbDataReader reader, Func<string, string, T> create, CancellationToken cancellationToken)
    {
        await reader.NextResultAsync(cancellationToken);
        List<T> items = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(create(reader.GetString(0), GetString(reader, 1) ?? ""));
        }

        return items;
    }

    private static void AddParameter(DbCommand command, string name, string value)
    {
        DbParameter parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private static string? GetString(DbDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }
}

/// <summary>
/// The type of a column, as <c>sys.columns</c> and <c>sys.types</c> give it.
/// </summary>
/// <remarks><c>MaxLength</c>: The size in bytes, or -1 for <c>max</c>.</remarks>
internal sealed record CatalogType(string Name, string Schema, bool IsUserDefined, int MaxLength, int Precision, int Scale);

/// <remarks><c>GeneratedAlwaysType</c>: 1 for <c>GENERATED ALWAYS AS ROW START</c>, 2 for <c>ROW END</c>, else 0.</remarks>
/// <remarks><c>PrimaryKeyOrdinal</c>: The 1-based position in the primary key, or 0.</remarks>
internal sealed record CatalogColumn(
    string Name,
    CatalogType Type,
    bool IsNullable,
    string? IdentitySeed,
    string? IdentityIncrement,
    string? ComputedDefinition,
    bool IsPersisted,
    bool IsSparse,
    bool IsRowGuid,
    int GeneratedAlwaysType,
    bool IsHidden,
    string? DefaultName,
    string? DefaultDefinition,
    string? MaskingFunction,
    int PrimaryKeyOrdinal);

/// <remarks><c>OnDelete</c>: For example <c>NO_ACTION</c> or <c>CASCADE</c>.</remarks>
internal sealed record CatalogForeignKey(
    string Name,
    IReadOnlyList<string> Columns,
    string ReferencedSchema,
    string ReferencedTable,
    IReadOnlyList<string> ReferencedColumns,
    string OnDelete,
    string OnUpdate);

/// <remarks><c>TypeDesc</c>: For example <c>CLUSTERED</c>, <c>NONCLUSTERED</c> or <c>NONCLUSTERED COLUMNSTORE</c>.</remarks>
/// <remarks><c>Filter</c>: The <c>WHERE</c> condition of a filtered index.</remarks>
internal sealed record CatalogIndex(
    string Name,
    string TypeDesc,
    bool IsUnique,
    bool IsPrimaryKey,
    bool IsUniqueConstraint,
    string? Filter,
    IReadOnlyList<CatalogIndexKey> Keys,
    IReadOnlyList<string> Included);

internal sealed record CatalogIndexKey(string Column, bool IsDescending);

internal sealed record CatalogCheck(string Name, string Definition);

internal sealed record CatalogTrigger(string Name, string Definition);