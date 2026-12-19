using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.Json;

using Glance.Core.Export;
using Glance.Core.Providers;
using Glance.Core.Query;
using Glance.Core.Schema;
using Glance.Providers.Sqlite;

using Xunit;

namespace Glance.Providers.Tests.Export;

public class DataExportTests
{
    private static readonly ConnectionProfile Chinook = new("Chinook", "sqlite", Path.Combine(AppContext.BaseDirectory, "chinook.db"));
    private static readonly ConnectionProfile Memory = new("Memory", "sqlite", ":memory:");

    private static readonly IReadOnlyList<ResultColumn> TwoColumns = [new("a", "TEXT"), new("b", "REAL")];

    private readonly SqliteProvider _provider = new();

    [Fact]
    public async Task WriteCsvAsyncQuotesFieldsAndUsesTheInvariantCulture()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        // In German, 2.5 is "2,5". The export must not use the culture of the user.
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            using MemoryStream stream = new();
            await DataExport.WriteCsvAsync(
                stream,
                TwoColumns,
                [["x,y", "say \"hi\""], [null, 2.5], ["line\nend", new byte[] { 1, 2 }]],
                TestContext.Current.CancellationToken);

            Assert.Equal(
                "a,b\r\n\"x,y\",\"say \"\"hi\"\"\"\r\n,2.5\r\n\"line\nend\",AQI=\r\n",
                Encoding.UTF8.GetString(stream.ToArray()));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public async Task WriteJsonAsyncWritesAnObjectForEachRowWithJsonTypes()
    {
        using MemoryStream stream = new();
        await DataExport.WriteJsonAsync(
            stream,
            TwoColumns,
            [["x", 2.5], [null, new byte[] { 1, 2 }], ["inf", double.PositiveInfinity]],
            TestContext.Current.CancellationToken);

        using JsonDocument json = JsonDocument.Parse(stream.ToArray());
        JsonElement[] rows = [.. json.RootElement.EnumerateArray()];
        Assert.Equal(3, rows.Length);
        Assert.Equal("x", rows[0].GetProperty("a").GetString());
        Assert.Equal(2.5, rows[0].GetProperty("b").GetDouble());
        Assert.Equal(JsonValueKind.Null, rows[1].GetProperty("a").ValueKind);
        Assert.Equal("AQI=", rows[1].GetProperty("b").GetString());
        Assert.Equal("Infinity", rows[2].GetProperty("b").GetString());
    }

    [Fact]
    public async Task TheInsertsOfChinookTracksRecreateEveryRow()
    {
        SchemaObject tracks = new("tracks", SchemaObjectKind.Table);
        await using DbConnection chinook = _provider.CreateConnection(Chinook, isReadOnly: true);
        await chinook.OpenAsync(TestContext.Current.CancellationToken);
        (IReadOnlyList<ResultColumn> columns, List<object?[]> original) = await ReadAllAsync(chinook, "SELECT * FROM tracks");

        using MemoryStream stream = new();
        await DataExport.WriteInsertsAsync(stream, _provider, "tracks", columns, original, TestContext.Current.CancellationToken);

        await using DbConnection copy = _provider.CreateConnection(Memory, isReadOnly: false);
        await copy.OpenAsync(TestContext.Current.CancellationToken);
        string ddl = await _provider.GetDdlAsync(chinook, tracks, TestContext.Current.CancellationToken);
        string inserts = Encoding.UTF8.GetString(stream.ToArray());
        // Microsoft.Data.Sqlite checks foreign keys, and the copy has no albums, genres and media_types tables.
        string setup = "PRAGMA foreign_keys = OFF;" + ddl;
        await using (QueryRunResult run = await QueryRunner.RunAsync(copy, _provider.SplitBatches(setup + inserts), TestContext.Current.CancellationToken))
        {
            Assert.Null(run.Error);
        }

        (_, List<object?[]> copied) = await ReadAllAsync(copy, "SELECT * FROM tracks");
        Assert.Equal(3503, copied.Count);
        Assert.Equal(original, copied);
    }

    private static async Task<(IReadOnlyList<ResultColumn> Columns, List<object?[]> Rows)> ReadAllAsync(DbConnection connection, string sql)
    {
        await using QueryResultReader reader = await QueryResultReader.ExecuteAsync(connection, sql, TestContext.Current.CancellationToken);
        List<object?[]> rows = [];
        while (!reader.IsComplete)
        {
            rows.AddRange(await reader.ReadPageAsync(1000, TestContext.Current.CancellationToken));
        }

        return (reader.Columns, rows);
    }
}