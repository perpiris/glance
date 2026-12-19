using System.Data.Common;

using Glance.Core.Providers;
using Glance.Core.Schema;
using Glance.Providers.Sqlite;

using Xunit;

namespace Glance.Providers.Tests.Sqlite;

public class ObjectDetailsTests
{
    private static readonly ConnectionProfile Chinook = new("Chinook", "sqlite", Path.Combine(AppContext.BaseDirectory, "chinook.db"));

    private readonly SqliteProvider _provider = new();

    [Fact]
    public async Task ReadsTheColumnsForeignKeyAndIndexOfChinookAlbums()
    {
        await using DbConnection connection = _provider.CreateConnection(Chinook, isReadOnly: true);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        ObjectDetails details = await _provider.GetObjectDetailsAsync(
            connection, new SchemaObject("albums", SchemaObjectKind.Table), TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                new ColumnInfo("AlbumId", "INTEGER", IsNullable: false, PrimaryKeyOrdinal: 1),
                new ColumnInfo("Title", "NVARCHAR(160)", IsNullable: false, PrimaryKeyOrdinal: 0),
                new ColumnInfo("ArtistId", "INTEGER", IsNullable: false, PrimaryKeyOrdinal: 0),
            ],
            details.Columns);

        ForeignKeyInfo foreignKey = Assert.Single(details.ForeignKeys);
        Assert.Equal(["ArtistId"], foreignKey.Columns);
        Assert.Equal("artists", foreignKey.ReferencedTable);
        Assert.Equal(["ArtistId"], foreignKey.ReferencedColumns);

        IndexInfo index = Assert.Single(details.Indexes);
        Assert.Equal("IFK_AlbumArtistId", index.Name);
        Assert.False(index.IsUnique);
        Assert.Equal(["ArtistId"], index.Columns);

        Assert.Empty(details.Triggers);
    }

    [Fact]
    public async Task ReadsACompositePrimaryKeyAndItsIndex()
    {
        await using DbConnection connection = _provider.CreateConnection(Chinook, isReadOnly: true);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        ObjectDetails details = await _provider.GetObjectDetailsAsync(
            connection, new SchemaObject("playlist_track", SchemaObjectKind.Table), TestContext.Current.CancellationToken);

        Assert.Equal([1, 2], details.Columns.Select(c => c.PrimaryKeyOrdinal));
        Assert.Equal(2, details.ForeignKeys.Count);

        // SQLite creates a unique index for a primary key that is not a single INTEGER column.
        IndexInfo primaryKeyIndex = Assert.Single(details.Indexes, i => i.IsUnique);
        Assert.StartsWith("sqlite_autoindex_", primaryKeyIndex.Name, StringComparison.Ordinal);
        Assert.Equal(["PlaylistId", "TrackId"], primaryKeyIndex.Columns);
    }

    [Fact]
    public async Task ReadsNullableColumnsCompositeKeysExpressionIndexesTriggersAndViews()
    {
        await using DbConnection connection = await OpenMemoryAsync("""
            CREATE TABLE parents (a INTEGER, b TEXT, PRIMARY KEY (a, b));
            CREATE TABLE children (
                id INTEGER PRIMARY KEY,
                pa INTEGER,
                pb TEXT,
                note,
                FOREIGN KEY (pa, pb) REFERENCES parents);
            CREATE UNIQUE INDEX children_note ON children (lower(note), id);
            CREATE TRIGGER z_after AFTER INSERT ON children BEGIN SELECT 1; END;
            CREATE TRIGGER a_before BEFORE INSERT ON children BEGIN SELECT 1; END;
            CREATE VIEW child_notes AS SELECT id, note FROM children;
            """);

        ObjectDetails children = await _provider.GetObjectDetailsAsync(
            connection, new SchemaObject("children", SchemaObjectKind.Table), TestContext.Current.CancellationToken);

        Assert.Equal(new ColumnInfo("note", "", IsNullable: true, PrimaryKeyOrdinal: 0), children.Columns[3]);

        ForeignKeyInfo foreignKey = Assert.Single(children.ForeignKeys);
        Assert.Equal(["pa", "pb"], foreignKey.Columns);
        Assert.Equal("parents", foreignKey.ReferencedTable);
        Assert.Empty(foreignKey.ReferencedColumns);

        IndexInfo index = Assert.Single(children.Indexes);
        Assert.True(index.IsUnique);
        Assert.Equal(["(expression)", "id"], index.Columns);

        Assert.Equal(["a_before", "z_after"], children.Triggers);

        ObjectDetails view = await _provider.GetObjectDetailsAsync(
            connection, new SchemaObject("child_notes", SchemaObjectKind.View), TestContext.Current.CancellationToken);

        Assert.Equal(["id", "note"], view.Columns.Select(c => c.Name));
        Assert.Empty(view.ForeignKeys);
        Assert.Empty(view.Indexes);
    }

    [Fact]
    public async Task ReadsANameWithQuotesAndSpaces()
    {
        await using DbConnection connection = await OpenMemoryAsync("CREATE TABLE \"it's a \"\"table\"\"\" (x INTEGER);");

        ObjectDetails details = await _provider.GetObjectDetailsAsync(
            connection, new SchemaObject("it's a \"table\"", SchemaObjectKind.Table), TestContext.Current.CancellationToken);

        Assert.Equal("x", Assert.Single(details.Columns).Name);
    }

    private async Task<DbConnection> OpenMemoryAsync(string setupSql)
    {
        DbConnection connection = _provider.CreateConnection(new ConnectionProfile("Memory", "sqlite", ":memory:"), isReadOnly: false);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using DbCommand setup = connection.CreateCommand();
        setup.CommandText = setupSql;
        await setup.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return connection;
    }
}