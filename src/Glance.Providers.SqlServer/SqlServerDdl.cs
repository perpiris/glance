using System.Globalization;

namespace Glance.Providers.SqlServer;

/// <summary>
/// Writes the DDL of a table or view from its catalog data. The DDL covers columns, keys, constraints, defaults,
/// computed and temporal columns, masks, indexes and triggers. It does not cover storage options, for example
/// partitions, file groups and compression, and it does not write permissions.
/// </summary>
internal static class SqlServerDdl
{
    private const string Indent = "    ";

    /// <summary>
    /// Returns the statements, each with <c>;</c> at the end and a <c>GO</c> line after it. Empty if the object does not exist.
    /// Only a comment for a history table.
    /// </summary>
    public static string Write(SqlServerCatalog catalog)
    {
        // SYSTEM_VERSIONING = ON in the DDL of the system-versioned table creates the history table. A CREATE TABLE of the
        // history table after it would fail, because the table exists then.
        if (catalog.HistoryOf is { } versionedTable)
        {
            return $"-- {Qualify(catalog.Schema, catalog.Name)} is the history table of {versionedTable}. The DDL of {versionedTable} creates it.";
        }

        List<string> statements = [];
        if (catalog.ObjectType == "U")
        {
            statements.Add(WriteTable(catalog));
        }
        else if (catalog.ObjectType == "V" && catalog.Definition is { } definition)
        {
            statements.Add(EndStatement(definition));
        }

        string table = Qualify(catalog.Schema, catalog.Name);
        statements.AddRange(catalog.Indexes.Where(i => !i.IsPrimaryKey && !i.IsUniqueConstraint).Select(i => WriteIndex(i, table)));
        statements.AddRange(catalog.Triggers.Select(t => EndStatement(t.Definition)));
        return string.Join(Environment.NewLine + Environment.NewLine, statements.Select(s => $"{s}{Environment.NewLine}GO"));
    }

    /// <summary>
    /// Writes a type as SQL Server shows it, for example <c>nvarchar(100)</c>, <c>decimal(10, 2)</c> or <c>varchar(max)</c>.
    /// A user-defined type is its name, with the quoted schema if <paramref name="isForDdl"/> is <see langword="true"/>.
    /// </summary>
    public static string WriteType(CatalogType type, bool isForDdl)
    {
        return type.Name switch
        {
            _ when type.IsUserDefined => isForDdl ? Qualify(type.Schema, type.Name) : type.Name,
            "char" or "varchar" or "binary" or "varbinary" => $"{type.Name}({Length(type.MaxLength, 1)})",
            // The size of nchar and nvarchar is in bytes, 2 for each character.
            "nchar" or "nvarchar" => $"{type.Name}({Length(type.MaxLength, 2)})",
            "decimal" or "numeric" => $"{type.Name}({Number(type.Precision)}, {Number(type.Scale)})",
            "datetime2" or "time" or "datetimeoffset" => $"{type.Name}({Number(type.Scale)})",
            // A vector has a header of 8 bytes, then 4 bytes for each dimension.
            "vector" => $"vector({Number((type.MaxLength - 8) / 4)})",
            // timestamp is the old name of rowversion.
            "timestamp" => "rowversion",
            _ => type.Name,
        };
    }

    public static string Quote(string name)
    {
        return $"[{name.Replace("]", "]]", StringComparison.Ordinal)}]";
    }

    private static string WriteTable(SqlServerCatalog catalog)
    {
        List<string> lines = [.. catalog.Columns.Select(WriteColumn)];
        lines.AddRange(catalog.Indexes.Where(i => i.IsPrimaryKey || i.IsUniqueConstraint).Select(WriteKeyConstraint));
        lines.AddRange(catalog.ForeignKeys.Select(WriteForeignKey));
        lines.AddRange(catalog.Checks.Select(c => $"CONSTRAINT {Quote(c.Name)} CHECK {c.Definition}"));
        if (catalog.Columns.FirstOrDefault(c => c.GeneratedAlwaysType == 1) is { } start
            && catalog.Columns.FirstOrDefault(c => c.GeneratedAlwaysType == 2) is { } end)
        {
            lines.Add($"PERIOD FOR SYSTEM_TIME ({Quote(start.Name)}, {Quote(end.Name)})");
        }

        string newLine = Environment.NewLine;
        string body = string.Join($",{newLine}", lines.Select(l => Indent + l));
        string versioning = catalog.HistoryTable is { } history
            ? $"{newLine}WITH (SYSTEM_VERSIONING = ON (HISTORY_TABLE = {history}))"
            : "";
        return $"CREATE TABLE {Qualify(catalog.Schema, catalog.Name)}{newLine}({newLine}{body}{newLine}){versioning};";
    }

    private static string WriteColumn(CatalogColumn column)
    {
        if (column.ComputedDefinition is { } computed)
        {
            return $"{Quote(column.Name)} AS {computed}{(column.IsPersisted ? " PERSISTED" : "")}";
        }

        List<string> parts = [Quote(column.Name), WriteType(column.Type, isForDdl: true)];
        if (column.IsSparse)
        {
            parts.Add("SPARSE");
        }

        if (column.MaskingFunction is { } mask)
        {
            parts.Add($"MASKED WITH (FUNCTION = '{mask.Replace("'", "''", StringComparison.Ordinal)}')");
        }

        if (column.IdentitySeed is { } seed)
        {
            parts.Add($"IDENTITY({seed}, {column.IdentityIncrement})");
        }

        if (column.GeneratedAlwaysType is 1 or 2)
        {
            parts.Add($"GENERATED ALWAYS AS ROW {(column.GeneratedAlwaysType == 1 ? "START" : "END")}{(column.IsHidden ? " HIDDEN" : "")}");
        }

        if (column.IsRowGuid)
        {
            parts.Add("ROWGUIDCOL");
        }

        parts.Add(column.IsNullable ? "NULL" : "NOT NULL");
        if (column.DefaultDefinition is { } defaultValue)
        {
            parts.Add($"CONSTRAINT {Quote(column.DefaultName ?? "")} DEFAULT {defaultValue}");
        }

        return string.Join(' ', parts);
    }

    private static string WriteKeyConstraint(CatalogIndex index)
    {
        string kind = index.IsPrimaryKey ? "PRIMARY KEY" : "UNIQUE";
        return $"CONSTRAINT {Quote(index.Name)} {kind} {index.TypeDesc} ({WriteKeys(index)})";
    }

    private static string WriteForeignKey(CatalogForeignKey foreignKey)
    {
        string columns = string.Join(", ", foreignKey.Columns.Select(Quote));
        string referencedColumns = string.Join(", ", foreignKey.ReferencedColumns.Select(Quote));
        return $"CONSTRAINT {Quote(foreignKey.Name)} FOREIGN KEY ({columns}) REFERENCES {Qualify(foreignKey.ReferencedSchema, foreignKey.ReferencedTable)} ({referencedColumns})"
            + WriteAction("DELETE", foreignKey.OnDelete)
            + WriteAction("UPDATE", foreignKey.OnUpdate);
    }

    private static string WriteAction(string trigger, string action)
    {
        // NO ACTION is the default, so the DDL leaves it out.
        return action == "NO_ACTION" ? "" : $" ON {trigger} {action.Replace('_', ' ')}";
    }

    private static string WriteIndex(CatalogIndex index, string table)
    {
        string unique = index.IsUnique ? "UNIQUE " : "";
        string filter = index.Filter is { } condition ? $" WHERE {condition}" : "";
        if (index.TypeDesc == "CLUSTERED COLUMNSTORE")
        {
            return $"CREATE CLUSTERED COLUMNSTORE INDEX {Quote(index.Name)} ON {table};";
        }

        if (index.TypeDesc == "NONCLUSTERED COLUMNSTORE")
        {
            string columns = string.Join(", ", index.Keys.Select(k => Quote(k.Column)));
            return $"CREATE NONCLUSTERED COLUMNSTORE INDEX {Quote(index.Name)} ON {table} ({columns}){filter};";
        }

        string include = index.Included.Count > 0 ? $" INCLUDE ({string.Join(", ", index.Included.Select(Quote))})" : "";
        return $"CREATE {unique}{index.TypeDesc} INDEX {Quote(index.Name)} ON {table} ({WriteKeys(index)}){include}{filter};";
    }

    private static string WriteKeys(CatalogIndex index)
    {
        return string.Join(", ", index.Keys.Select(k => $"{Quote(k.Column)} {(k.IsDescending ? "DESC" : "ASC")}"));
    }

    private static string EndStatement(string definition)
    {
        string trimmed = definition.Trim();
        return trimmed.EndsWith(';') ? trimmed : trimmed + ";";
    }

    private static string Qualify(string schema, string name)
    {
        return $"{Quote(schema)}.{Quote(name)}";
    }

    private static string Length(int maxLength, int bytesPerCharacter)
    {
        return maxLength == -1 ? "max" : Number(maxLength / bytesPerCharacter);
    }

    private static string Number(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }
}