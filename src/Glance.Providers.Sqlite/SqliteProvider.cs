using System.Data.Common;
using System.Globalization;

using Glance.Core.Providers;
using Glance.Core.Schema;

using Microsoft.Data.Sqlite;

using SQLitePCL;

namespace Glance.Providers.Sqlite;

public sealed class SqliteProvider : IDatabaseProvider
{
    public string Id => "sqlite";

    public bool IsLockError(DbException exception)
    {
        // SQLITE_BUSY: another connection holds the lock. SQLITE_LOCKED: a conflict on the same connection.
        return exception is SqliteException { SqliteErrorCode: 5 or 6 };
    }

    public bool IsReadOnlyError(DbException exception)
    {
        // SQLITE_READONLY: the connection is in read-only mode. SQLITE_ERROR with "too many attached databases": the
        // read-only connection allows no ATTACH and no VACUUM INTO, see OnReadOnlyConnectionOpened.
        return exception is SqliteException { SqliteErrorCode: 8 }
            || (exception is SqliteException { SqliteErrorCode: 1 } && exception.Message.Contains("too many attached databases", StringComparison.Ordinal));
    }

    public void Interrupt(DbConnection connection)
    {
        // The handle is null before the connection opens. sqlite3_interrupt is safe to call from another thread.
        if (connection is SqliteConnection { Handle: { } handle })
        {
            raw.sqlite3_interrupt(handle);
        }
    }

    /// <summary>
    /// <c>Mode=ReadOnly</c> refuses all writes to the database file, but <c>VACUUM INTO</c> writes a copy to a new file,
    /// and <c>ATTACH</c> opens other files. A limit of 0 attached databases stops both, at the connection level.
    /// </summary>
    private static void OnReadOnlyConnectionOpened(object sender, System.Data.StateChangeEventArgs e)
    {
        if (e.CurrentState == System.Data.ConnectionState.Open)
        {
            raw.sqlite3_limit(((SqliteConnection)sender).Handle, raw.SQLITE_LIMIT_ATTACHED, 0);
        }
    }

    public DbConnection CreateConnection(ConnectionProfile profile, bool isReadOnly)
    {
        ArgumentNullException.ThrowIfNull(profile);

        SqliteConnectionStringBuilder builder = new()
        {
            DataSource = profile.DataSource,
            // ReadWrite and not ReadWriteCreate: a wrong path must fail, not create an empty database.
            Mode = isReadOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,
            // How long a command waits for a lock that another connection holds, for example another tab. The default is
            // 30 seconds, and Microsoft.Data.Sqlite waits on the calling thread, so the app would not respond for that long.
            DefaultTimeout = 5,
        };
        SqliteConnection connection = new(builder.ConnectionString);
        if (isReadOnly)
        {
            connection.StateChange += OnReadOnlyConnectionOpened;
        }

        return connection;
    }

    public Task VerifyReadOnlyAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        // Mode=ReadOnly makes SQLite refuse every write, so the connection has nothing to check.
        return Task.CompletedTask;
    }

    public string QuoteIdentifier(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        // In a quoted name, SQLite reads 2 double quotes as 1.
        return $"\"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    public string FormatLiteral(object? value)
    {
        return value switch
        {
            null or DBNull => "NULL",
            bool flag => flag ? "1" : "0",
            double number => FormatReal(number),
            float number => FormatReal(number),
            long or int or short or byte or sbyte or ushort or uint or ulong or decimal =>
                Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
            byte[] bytes => $"X'{Convert.ToHexString(bytes)}'",
            DateTime dateTime => QuoteText(dateTime.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture)),
            IFormattable formattable => QuoteText(formattable.ToString(null, CultureInfo.InvariantCulture)),
            _ => QuoteText(value.ToString() ?? ""),
        };
    }

    public IReadOnlyList<string> SplitBatches(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);

        // sqlite3_complete is the SQLite tokeniser: it knows ';' in strings, comments and trigger bodies.
        // SQLitePCLRaw comes with Microsoft.Data.Sqlite. Init() is necessary before the first SQLite call.
        Batteries_V2.Init();

        List<string> batches = [];
        int start = 0;
        for (int end = sql.IndexOf(';'); end >= 0; end = sql.IndexOf(';', end + 1))
        {
            string candidate = sql[start..(end + 1)];
            if (raw.sqlite3_complete(candidate) != 0)
            {
                AddBatch(batches, candidate);
                start = end + 1;
            }
        }

        AddBatch(batches, sql[start..]);
        return batches;
    }

    public async Task<DatabaseSchema> GetSchemaAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        await using DbCommand command = connection.CreateCommand();
        // Names that start with "sqlite_" are internal tables of SQLite.
        command.CommandText = """
            SELECT name, type
            FROM sqlite_master
            WHERE type IN ('table', 'view') AND name NOT LIKE 'sqlite\_%' ESCAPE '\'
            ORDER BY name COLLATE NOCASE
            """;

        List<SchemaObject> objects = [];
        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            SchemaObjectKind kind = reader.GetString(1) == "view" ? SchemaObjectKind.View : SchemaObjectKind.Table;
            objects.Add(new SchemaObject(reader.GetString(0), kind));
        }

        return new DatabaseSchema(objects);
    }

    public async Task<ObjectDetails> GetObjectDetailsAsync(DbConnection connection, SchemaObject schemaObject, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(schemaObject);

        IReadOnlyList<ColumnInfo> columns = await ReadColumnsAsync(connection, schemaObject.Name, cancellationToken);
        // A view has columns only.
        return schemaObject.Kind == SchemaObjectKind.View
            ? new ObjectDetails(columns, [], [], [])
            : new ObjectDetails(
                columns,
                await ReadForeignKeysAsync(connection, schemaObject.Name, cancellationToken),
                await ReadIndexesAsync(connection, schemaObject.Name, cancellationToken),
                await ReadTriggersAsync(connection, schemaObject.Name, cancellationToken));
    }

    public async Task<string> GetDdlAsync(DbConnection connection, SchemaObject schemaObject, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(schemaObject);

        // SQLite keeps the original CREATE text of each object. The sql of an automatic index is NULL:
        // its table's CREATE text makes it.
        await using DbCommand command = CreateObjectCommand(
            connection,
            """
            SELECT sql
            FROM sqlite_master
            WHERE tbl_name = $name AND sql IS NOT NULL
            ORDER BY CASE type WHEN 'table' THEN 0 WHEN 'view' THEN 0 WHEN 'index' THEN 1 ELSE 2 END, name COLLATE NOCASE
            """,
            schemaObject.Name);
        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        List<string> statements = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            statements.Add($"{reader.GetString(0)};");
        }

        return string.Join(Environment.NewLine + Environment.NewLine, statements);
    }

    // The Read*Async methods give the name to the pragma functions as a parameter, so a name is never put into the SQL text.

    private static async Task<IReadOnlyList<ColumnInfo>> ReadColumnsAsync(DbConnection connection, string name, CancellationToken cancellationToken)
    {
        List<ColumnInfo> columns = [];
        await using DbCommand command = CreateObjectCommand(
            connection, """SELECT name, type, "notnull", pk FROM pragma_table_info($name) ORDER BY cid""", name);
        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(new ColumnInfo(reader.GetString(0), reader.GetString(1), reader.GetInt64(2) == 0, reader.GetInt32(3)));
        }

        return columns;
    }

    private static async Task<IReadOnlyList<ForeignKeyInfo>> ReadForeignKeysAsync(DbConnection connection, string name, CancellationToken cancellationToken)
    {
        List<ForeignKeyInfo> foreignKeys = [];
        await using DbCommand command = CreateObjectCommand(
            connection, """SELECT id, "table", "from", "to" FROM pragma_foreign_key_list($name) ORDER BY id, seq""", name);
        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        long currentId = -1;
        List<string> from = [];
        List<string> to = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            long id = reader.GetInt64(0);
            if (id != currentId)
            {
                currentId = id;
                from = [];
                to = [];
                foreignKeys.Add(new ForeignKeyInfo(from, reader.GetString(1), to));
            }

            from.Add(reader.GetString(2));
            // "to" is NULL if the key refers to the primary key without naming its columns.
            if (!reader.IsDBNull(3))
            {
                to.Add(reader.GetString(3));
            }
        }

        return foreignKeys;
    }

    private static async Task<IReadOnlyList<IndexInfo>> ReadIndexesAsync(DbConnection connection, string name, CancellationToken cancellationToken)
    {
        List<IndexInfo> indexes = [];
        await using DbCommand command = CreateObjectCommand(
            connection,
            """
            SELECT il.name, il."unique", ii.name
            FROM pragma_index_list($name) AS il
            JOIN pragma_index_info(il.name) AS ii
            ORDER BY il.name COLLATE NOCASE, ii.seqno
            """,
            name);
        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        List<string> indexColumns = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            string indexName = reader.GetString(0);
            if (indexes.Count == 0 || indexes[^1].Name != indexName)
            {
                indexColumns = [];
                indexes.Add(new IndexInfo(indexName, reader.GetInt64(1) != 0, indexColumns));
            }

            // The column name is NULL for an expression.
            indexColumns.Add(reader.IsDBNull(2) ? "(expression)" : reader.GetString(2));
        }

        return indexes;
    }

    private static async Task<IReadOnlyList<string>> ReadTriggersAsync(DbConnection connection, string name, CancellationToken cancellationToken)
    {
        List<string> triggers = [];
        await using DbCommand command = CreateObjectCommand(
            connection, "SELECT name FROM sqlite_master WHERE type = 'trigger' AND tbl_name = $name ORDER BY name COLLATE NOCASE", name);
        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            triggers.Add(reader.GetString(0));
        }

        return triggers;
    }

    private static DbCommand CreateObjectCommand(DbConnection connection, string sql, string name)
    {
        DbCommand command = connection.CreateCommand();
        command.CommandText = sql;
        DbParameter parameter = command.CreateParameter();
        parameter.ParameterName = "$name";
        parameter.Value = name;
        command.Parameters.Add(parameter);
        return command;
    }

    private static string FormatReal(double number)
    {
        // SQLite has no literal for infinity, but a number that is too large to store reads as infinity.
        if (double.IsInfinity(number))
        {
            return number > 0 ? "9e999" : "-9e999";
        }

        // NaN cannot be stored: SQLite stores it as NULL.
        if (double.IsNaN(number))
        {
            return "NULL";
        }

        // "R" gives the shortest text that reads back as the same value. A ".0" keeps a whole number REAL.
        string text = number.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('.', StringComparison.Ordinal) || text.Contains('E', StringComparison.Ordinal) ? text : $"{text}.0";
    }

    private static string QuoteText(string text)
    {
        return $"'{text.Replace("'", "''", StringComparison.Ordinal)}'";
    }

    private static void AddBatch(List<string> batches, string text)
    {
        string trimmed = text.Trim();
        if (trimmed.Length > 0 && trimmed != ";")
        {
            batches.Add(trimmed);
        }
    }
}