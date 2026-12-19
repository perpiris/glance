using System.Data.Common;

using Glance.Core.Providers;
using Glance.Core.Schema;

using Microsoft.Data.Sqlite;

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
}