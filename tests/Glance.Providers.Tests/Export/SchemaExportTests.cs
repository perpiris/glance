using System.Data.Common;
using System.Text.Json;

using Glance.Core.Export;
using Glance.Core.Providers;
using Glance.Core.Query;
using Glance.Core.Schema;
using Glance.Providers.Sqlite;

using Xunit;

namespace Glance.Providers.Tests.Export;

public class SchemaExportTests
{
    private static readonly ConnectionProfile Chinook = new("Chinook", "sqlite", Path.Combine(AppContext.BaseDirectory, "chinook.db"));

    private readonly SqliteProvider _provider = new();

    [Fact]
    public async Task GetDdlAsyncReturnsTheTableThenItsIndexes()
    {
        await using DbConnection connection = await OpenChinookAsync();

        string ddl = await _provider.GetDdlAsync(connection, new SchemaObject("albums", SchemaObjectKind.Table), TestContext.Current.CancellationToken);

        int table = ddl.IndexOf("CREATE TABLE \"albums\"", StringComparison.Ordinal);
        int index = ddl.IndexOf("CREATE INDEX [IFK_AlbumArtistId]", StringComparison.Ordinal);
        Assert.True(table == 0, ddl);
        Assert.True(index > table, ddl);
        Assert.EndsWith(";", ddl, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSqlExportOfChinookCreatesTheSameSchema()
    {
        await using DbConnection chinook = await OpenChinookAsync();
        IReadOnlyList<ExportedObject> original = await SchemaExport.ReadAsync(_provider, chinook, TestContext.Current.CancellationToken);

        IReadOnlyList<ExportedObject> copy = await RecreateAsync(SchemaExport.ToSql("chinook.db", original));

        Assert.Equal(SchemaExport.ToJson("chinook.db", original), SchemaExport.ToJson("chinook.db", copy));
    }

    [Fact]
    public async Task ReadAsyncPutsATableAfterTheTablesThatItRefersTo()
    {
        await using DbConnection source = await OpenMemoryAsync("""
            CREATE TABLE a_lines (id INTEGER PRIMARY KEY, order_id INTEGER REFERENCES m_orders (id));
            CREATE TABLE m_orders (id INTEGER PRIMARY KEY, customer_id INTEGER REFERENCES z_customers (id));
            CREATE TABLE z_customers (id INTEGER PRIMARY KEY, parent_id INTEGER REFERENCES z_customers (id));
            CREATE TABLE b_notes (id INTEGER PRIMARY KEY);
            """);

        IReadOnlyList<ExportedObject> objects = await SchemaExport.ReadAsync(_provider, source, TestContext.Current.CancellationToken);

        // A table without references keeps its place. A reference to the same table does not change the order.
        Assert.Equal(["z_customers", "m_orders", "a_lines", "b_notes"], objects.Select(o => o.SchemaObject.Name));
    }

    [Fact]
    public async Task TheSqlExportKeepsViewsTriggersAndUniqueConstraints()
    {
        await using DbConnection source = await OpenMemoryAsync("""
            CREATE VIEW a_view AS SELECT name FROM z_table;
            CREATE TABLE z_table (id INTEGER PRIMARY KEY, name TEXT UNIQUE);
            CREATE TRIGGER z_trigger AFTER INSERT ON z_table BEGIN SELECT 1; END;
            """);
        IReadOnlyList<ExportedObject> original = await SchemaExport.ReadAsync(_provider, source, TestContext.Current.CancellationToken);

        // The view comes after the table that it uses, though its name comes first.
        Assert.Equal(["z_table", "a_view"], original.Select(o => o.SchemaObject.Name));

        IReadOnlyList<ExportedObject> copy = await RecreateAsync(SchemaExport.ToSql("memory", original));

        Assert.Equal(SchemaExport.ToJson("memory", original), SchemaExport.ToJson("memory", copy));
        Assert.Equal(["z_trigger"], copy[0].Details.Triggers);
    }

    [Fact]
    public async Task ToMarkdownWritesATableForEachObject()
    {
        await using DbConnection connection = await OpenChinookAsync();
        IReadOnlyList<ExportedObject> objects = await SchemaExport.ReadAsync(_provider, connection, TestContext.Current.CancellationToken);

        string markdown = SchemaExport.ToMarkdown("chinook.db", objects);

        Assert.StartsWith("# Schema of chinook.db", markdown, StringComparison.Ordinal);
        Assert.Contains("## Tables", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("## Views", markdown, StringComparison.Ordinal);
        Assert.Contains("### albums", markdown, StringComparison.Ordinal);
        Assert.Contains("| AlbumId | INTEGER | no | PK |", markdown, StringComparison.Ordinal);
        Assert.Contains("| ArtistId | INTEGER | no | FK → artists.ArtistId |", markdown, StringComparison.Ordinal);
        Assert.Contains("- IFK\\_AlbumArtistId (ArtistId)", markdown, StringComparison.Ordinal);
        Assert.Contains("### invoice\\_items", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ToMarkdownEscapesAPipeInAName()
    {
        await using DbConnection connection = await OpenMemoryAsync("CREATE TABLE t (\"a|b\" TEXT);");
        IReadOnlyList<ExportedObject> objects = await SchemaExport.ReadAsync(_provider, connection, TestContext.Current.CancellationToken);

        string markdown = SchemaExport.ToMarkdown("memory", objects);

        Assert.Contains("| a\\|b | TEXT | yes |  |", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ToJsonWritesTheObjectsWithCamelCaseNames()
    {
        await using DbConnection connection = await OpenChinookAsync();
        IReadOnlyList<ExportedObject> objects = await SchemaExport.ReadAsync(_provider, connection, TestContext.Current.CancellationToken);

        using JsonDocument json = JsonDocument.Parse(SchemaExport.ToJson("chinook.db", objects));

        JsonElement root = json.RootElement;
        Assert.Equal("chinook.db", root.GetProperty("database").GetString());
        // artists comes first, because albums refers to it.
        JsonElement albums = root.GetProperty("objects").EnumerateArray().Single(o => o.GetProperty("name").GetString() == "albums");
        Assert.Equal("albums", albums.GetProperty("name").GetString());
        Assert.Equal("Table", albums.GetProperty("kind").GetString());
        JsonElement albumId = albums.GetProperty("columns")[0];
        Assert.Equal("AlbumId", albumId.GetProperty("name").GetString());
        Assert.Equal(1, albumId.GetProperty("primaryKeyOrdinal").GetInt32());
        Assert.Equal("artists", albums.GetProperty("foreignKeys")[0].GetProperty("referencedTable").GetString());
    }

    private async Task<IReadOnlyList<ExportedObject>> RecreateAsync(string sql)
    {
        await using DbConnection target = await OpenMemoryAsync("");
        await using (QueryRunResult run = await QueryRunner.RunAsync(target, _provider.SplitBatches(sql), TestContext.Current.CancellationToken))
        {
            Assert.Null(run.Error);
        }

        return await SchemaExport.ReadAsync(_provider, target, TestContext.Current.CancellationToken);
    }

    private async Task<DbConnection> OpenChinookAsync()
    {
        DbConnection connection = _provider.CreateConnection(Chinook, isReadOnly: true);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        return connection;
    }

    private async Task<DbConnection> OpenMemoryAsync(string setupSql)
    {
        DbConnection connection = _provider.CreateConnection(new ConnectionProfile("Memory", "sqlite", ":memory:"), isReadOnly: false);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        if (setupSql.Length > 0)
        {
            await using DbCommand setup = connection.CreateCommand();
            setup.CommandText = setupSql;
            await setup.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        return connection;
    }
}