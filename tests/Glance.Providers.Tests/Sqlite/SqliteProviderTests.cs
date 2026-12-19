using System.Data.Common;

using Glance.Core.Providers;
using Glance.Core.Schema;
using Glance.Providers.Sqlite;

using Microsoft.Data.Sqlite;

using Xunit;

namespace Glance.Providers.Tests.Sqlite;

public class SqliteProviderTests
{
    private const int SqliteReadOnly = 8;
    private const int SqliteCantOpen = 14;

    private static readonly ConnectionProfile Chinook = new("Chinook", "sqlite", Path.Combine(AppContext.BaseDirectory, "chinook.db"));

    private readonly SqliteProvider _provider = new();

    [Fact]
    public async Task GetSchemaAsyncListsTheChinookTablesSortedByName()
    {
        await using DbConnection connection = _provider.CreateConnection(Chinook, isReadOnly: true);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        DatabaseSchema schema = await _provider.GetSchemaAsync(connection, TestContext.Current.CancellationToken);

        string[] expected =
        [
            "albums", "artists", "customers", "employees", "genres", "invoice_items",
            "invoices", "media_types", "playlist_track", "playlists", "tracks",
        ];
        Assert.Equal(expected, schema.Objects.Select(o => o.Name));
        Assert.All(schema.Objects, o => Assert.Equal(SchemaObjectKind.Table, o.Kind));
    }

    [Fact]
    public async Task GetSchemaAsyncListsViewsAndHidesInternalTables()
    {
        ConnectionProfile memory = new("Memory", "sqlite", ":memory:");
        await using DbConnection connection = _provider.CreateConnection(memory, isReadOnly: false);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using (DbCommand setup = connection.CreateCommand())
        {
            // AUTOINCREMENT makes SQLite create the internal table sqlite_sequence.
            setup.CommandText = """
                CREATE TABLE notes (id INTEGER PRIMARY KEY AUTOINCREMENT, text TEXT);
                INSERT INTO notes (text) VALUES ('a');
                CREATE VIEW note_texts AS SELECT text FROM notes;
                """;
            await setup.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        DatabaseSchema schema = await _provider.GetSchemaAsync(connection, TestContext.Current.CancellationToken);

        Assert.Equal(
            [new SchemaObject("note_texts", SchemaObjectKind.View), new SchemaObject("notes", SchemaObjectKind.Table)],
            schema.Objects);
    }

    [Fact]
    public async Task ReadOnlyConnectionRefusesWrites()
    {
        await using DbConnection connection = _provider.CreateConnection(Chinook, isReadOnly: true);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using DbCommand command = connection.CreateCommand();
        command.CommandText = "DELETE FROM artists";

        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));

        Assert.Equal(SqliteReadOnly, exception.SqliteErrorCode);
    }

    [Fact]
    public async Task OpenFailsForAMissingFileAndDoesNotCreateIt()
    {
        string path = Path.Combine(Path.GetTempPath(), $"glance-missing-{Guid.NewGuid():N}.db");
        ConnectionProfile missing = new("Missing", "sqlite", path);
        await using DbConnection connection = _provider.CreateConnection(missing, isReadOnly: false);

        SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
            () => connection.OpenAsync(TestContext.Current.CancellationToken));

        Assert.Equal(SqliteCantOpen, exception.SqliteErrorCode);
        Assert.False(File.Exists(path));
    }
}