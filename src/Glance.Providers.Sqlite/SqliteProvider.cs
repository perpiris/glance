using System.Data.Common;

using Glance.Core.Providers;
using Glance.Core.Schema;

using Microsoft.Data.Sqlite;

using SQLitePCL;

namespace Glance.Providers.Sqlite;

public sealed class SqliteProvider : IDatabaseProvider
{
    public string Id => "sqlite";

    public DbConnection CreateConnection(ConnectionProfile profile, bool isReadOnly)
    {
        ArgumentNullException.ThrowIfNull(profile);

        SqliteConnectionStringBuilder builder = new()
        {
            DataSource = profile.DataSource,
            // ReadWrite and not ReadWriteCreate: a wrong path must fail, not create an empty database.
            Mode = isReadOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,
        };
        return new SqliteConnection(builder.ConnectionString);
    }

    public IReadOnlyList<string> SplitBatches(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);

        // sqlite3_complete is the SQLite tokenizer: it knows ';' in strings, comments and trigger bodies.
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

    private static void AddBatch(List<string> batches, string text)
    {
        string trimmed = text.Trim();
        if (trimmed.Length > 0 && trimmed != ";")
        {
            batches.Add(trimmed);
        }
    }
}