using System.Diagnostics;
using System.Text.Json;

using Glance.Core.Agents;
using Glance.Core.Providers;
using Glance.Core.Schema;
using Glance.Core.Settings;
using Glance.Providers.Sqlite;

using Microsoft.Data.Sqlite;

using Xunit;

namespace Glance.Providers.Tests.Agents;

public sealed class AgentGatewayTests : IAppPaths, IDisposable
{
    private static readonly AgentCaller Caller = new("claude-code", "session-1");

    private readonly ConnectionStore _store;
    private readonly AuditLog _audit;
    private readonly ConnectionProfile _chinook = new("chinook.db", "sqlite", Path.Combine(AppContext.BaseDirectory, "chinook.db"));

    public AgentGatewayTests()
    {
        DataFolder = Path.Combine(Path.GetTempPath(), $"glance-tests-{Guid.NewGuid():N}");
        _store = new ConnectionStore(this);
        _audit = new AuditLog(this);
    }

    public string DataFolder { get; }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(DataFolder))
        {
            Directory.Delete(DataFolder, recursive: true);
        }
    }

    [Fact]
    public async Task ListConnectionsReturnsOnlyTheExposedNamesAndMakesThemUnique()
    {
        await _store.AddRecentAsync(new ConnectionProfile("hidden.db", "sqlite", @"C:\data\hidden.db"), Token);
        await _store.SetExposedAsync(_chinook, isExposed: true, Token);
        await _store.SetExposedAsync(new ConnectionProfile("chinook.db", "sqlite", @"C:\copy\chinook.db"), isExposed: true, Token);

        IReadOnlyList<string> names = await CreateGateway().ListConnectionsAsync(Caller, Token);

        Assert.Equal(["chinook.db", "chinook.db (2)"], names);
        AuditEntry entry = Assert.Single(await _audit.GetRecentAsync(10, Token));
        Assert.Equal(AgentGateway.ListConnectionsTool, entry.Start.Tool);
        Assert.Equal(AuditStatus.Success, entry.Outcome?.Status);
        Assert.Equal(2, entry.Outcome?.RowsReturned);
    }

    [Fact]
    public async Task RunQueryReturnsTheRowsAndLogsTheCall()
    {
        await _store.SetExposedAsync(_chinook, isExposed: true, Token);

        AgentQueryResult result = await CreateGateway().RunQueryAsync(
            Caller, "chinook.db", "SELECT ArtistId, Name FROM artists WHERE ArtistId <= 2 ORDER BY ArtistId", "find the first artists", Token);

        Assert.Equal(["ArtistId", "Name"], result.Columns.Select(c => c.Name));
        Assert.Equal([1L, 2L], result.Rows.Select(r => r[0]));
        Assert.False(result.IsTruncated);
        AuditEntry entry = Assert.Single(await _audit.GetRecentAsync(10, Token));
        Assert.Equal("find the first artists", entry.Start.Purpose);
        Assert.Equal("chinook.db", entry.Start.ConnectionName);
        Assert.StartsWith("SELECT ArtistId", entry.Start.SqlText, StringComparison.Ordinal);
        Assert.Equal(AuditStatus.Success, entry.Outcome?.Status);
        Assert.Equal(2, entry.Outcome?.RowsReturned);
    }

    [Fact]
    public async Task RunQueryStopsAtTheRowLimit()
    {
        await _store.SetExposedAsync(_chinook, isExposed: true, Token);

        AgentQueryResult result = await CreateGateway(new AgentLimits(5, TimeSpan.FromSeconds(30)))
            .RunQueryAsync(Caller, "chinook.db", "SELECT * FROM tracks", "look at tracks", Token);

        Assert.Equal(5, result.Rows.Count);
        Assert.True(result.IsTruncated);
        Assert.True(Assert.Single(await _audit.GetRecentAsync(10, Token)).Outcome?.IsTruncated);
    }

    [Theory]
    [InlineData("DELETE FROM artists")]
    [InlineData("UPDATE artists SET Name = 'x'")]
    [InlineData("INSERT INTO artists (Name) VALUES ('x')")]
    [InlineData("CREATE TABLE notes (id INTEGER)")]
    [InlineData("DROP TABLE artists")]
    [InlineData("PRAGMA user_version = 5")]
    public async Task TheConnectionBlocksWritesAndTheLogKeepsThem(string sql)
    {
        await _store.SetExposedAsync(_chinook, isExposed: true, Token);

        AgentException exception = await Assert.ThrowsAsync<AgentException>(
            () => CreateGateway().RunQueryAsync(Caller, "chinook.db", sql, "test a write", Token));

        Assert.Equal(AuditStatus.Blocked, exception.Status);
        AuditEntry entry = Assert.Single(await _audit.GetRecentAsync(10, Token));
        Assert.Equal(sql, entry.Start.SqlText);
        Assert.Equal(AuditStatus.Blocked, entry.Outcome?.Status);
    }

    [Fact]
    public async Task TheConnectionBlocksVacuumIntoAndAttachBecauseTheyWriteOtherFiles()
    {
        await _store.SetExposedAsync(_chinook, isExposed: true, Token);
        string copy = Path.Combine(DataFolder, "copy.db");
        AgentGateway gateway = CreateGateway();

        AgentException vacuum = await Assert.ThrowsAsync<AgentException>(
            () => gateway.RunQueryAsync(Caller, "chinook.db", $"VACUUM INTO '{copy}'", "copy the database", Token));
        AgentException attach = await Assert.ThrowsAsync<AgentException>(
            () => gateway.RunQueryAsync(Caller, "chinook.db", $"ATTACH DATABASE '{copy}' AS other", "open another file", Token));

        Assert.Equal(AuditStatus.Blocked, vacuum.Status);
        Assert.Equal(AuditStatus.Blocked, attach.Status);
        Assert.False(File.Exists(copy));
    }

    [Fact]
    public async Task AConnectionThatIsNotExposedIsAnError()
    {
        await _store.AddRecentAsync(_chinook, Token);

        AgentException exception = await Assert.ThrowsAsync<AgentException>(
            () => CreateGateway().RunQueryAsync(Caller, "chinook.db", "SELECT 1", "test", Token));

        Assert.Equal(AuditStatus.Error, exception.Status);
        Assert.Contains("list_connections", exception.Message, StringComparison.Ordinal);
        Assert.Equal(AuditStatus.Error, Assert.Single(await _audit.GetRecentAsync(10, Token)).Outcome?.Status);
    }

    [Theory]
    [InlineData("SELECT 1", "")]
    [InlineData("SELECT 1; SELECT 2", "two queries")]
    [InlineData("  ", "nothing")]
    public async Task AWrongCallIsAnErrorAndTheLogKeepsIt(string sql, string purpose)
    {
        await _store.SetExposedAsync(_chinook, isExposed: true, Token);

        AgentException exception = await Assert.ThrowsAsync<AgentException>(
            () => CreateGateway().RunQueryAsync(Caller, "chinook.db", sql, purpose, Token));

        Assert.Equal(AuditStatus.Error, exception.Status);
        AuditEntry entry = Assert.Single(await _audit.GetRecentAsync(10, Token));
        Assert.Equal(sql, entry.Start.SqlText);
        Assert.Equal(exception.Message, entry.Outcome?.ErrorMessage);
    }

    [Fact]
    public async Task AQueryThatRunsTooLongStopsAtTheTimeout()
    {
        await _store.SetExposedAsync(_chinook, isExposed: true, Token);
        Stopwatch stopwatch = Stopwatch.StartNew();

        AgentException exception = await Assert.ThrowsAsync<AgentException>(
            () => CreateGateway(new AgentLimits(500, TimeSpan.FromSeconds(1))).RunQueryAsync(
                Caller,
                "chinook.db",
                "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n) SELECT count(*) FROM n",
                "count forever",
                Token));

        Assert.Equal(AuditStatus.Timeout, exception.Status);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"The call took {stopwatch.Elapsed}.");
        Assert.Equal(AuditStatus.Timeout, Assert.Single(await _audit.GetRecentAsync(10, Token)).Outcome?.Status);
    }

    [Fact]
    public async Task ListTablesReturnsTheTablesAndViews()
    {
        await _store.SetExposedAsync(_chinook, isExposed: true, Token);

        IReadOnlyList<SchemaObject> objects = await CreateGateway().ListTablesAsync(Caller, "chinook.db", Token);

        Assert.Contains(new SchemaObject("artists", SchemaObjectKind.Table), objects);
        Assert.Equal(11, objects.Count);
        AuditEntry entry = Assert.Single(await _audit.GetRecentAsync(10, Token));
        Assert.Equal((AgentGateway.ListTablesTool, AuditStatus.Success, 11), (entry.Start.Tool, entry.Outcome?.Status, entry.Outcome?.RowsReturned));
    }

    [Fact]
    public async Task DescribeTableReturnsTheColumnsAndKeysAndFindsTheNameWithoutCase()
    {
        await _store.SetExposedAsync(_chinook, isExposed: true, Token);

        (SchemaObject table, ObjectDetails details) = await CreateGateway().DescribeTableAsync(Caller, "chinook.db", "", "ALBUMS", Token);

        Assert.Equal("albums", table.Name);
        Assert.Equal(["AlbumId", "Title", "ArtistId"], details.Columns.Select(c => c.Name));
        Assert.Equal(["artists.ArtistId"], details.GetReferences("ArtistId"));
    }

    [Fact]
    public async Task DescribeTableOfAMissingTableIsAnError()
    {
        await _store.SetExposedAsync(_chinook, isExposed: true, Token);

        AgentException exception = await Assert.ThrowsAsync<AgentException>(
            () => CreateGateway().DescribeTableAsync(Caller, "chinook.db", "", "nothing", Token));

        Assert.Contains(AgentGateway.ListTablesTool, exception.Message, StringComparison.Ordinal);
        Assert.Equal(AuditStatus.Error, Assert.Single(await _audit.GetRecentAsync(10, Token)).Outcome?.Status);
    }

    [Fact]
    public async Task SampleRowsReturnsTheFirstRowsAndLogsTheSql()
    {
        await _store.SetExposedAsync(_chinook, isExposed: true, Token);

        AgentQueryResult result = await CreateGateway().SampleRowsAsync(Caller, "chinook.db", "", "genres", 3, Token);

        Assert.Equal(3, result.Rows.Count);
        Assert.True(result.IsTruncated);
        AuditEntry entry = Assert.Single(await _audit.GetRecentAsync(10, Token));
        Assert.Equal("SELECT * FROM \"genres\"", entry.Start.SqlText);
        Assert.Equal(3, entry.Outcome?.RowsReturned);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(501)]
    public async Task SampleRowsRefusesACountOutsideTheLimit(int count)
    {
        await _store.SetExposedAsync(_chinook, isExposed: true, Token);

        await Assert.ThrowsAsync<AgentException>(() => CreateGateway().SampleRowsAsync(Caller, "chinook.db", "", "genres", count, Token));
    }

    [Fact]
    public async Task SampleRowsQuotesTheNameSoItCannotAddSql()
    {
        await _store.SetExposedAsync(_chinook, isExposed: true, Token);

        AgentException exception = await Assert.ThrowsAsync<AgentException>(
            () => CreateGateway().SampleRowsAsync(Caller, "chinook.db", "", "genres; DELETE FROM genres", 3, Token));

        Assert.Equal(AuditStatus.Error, exception.Status);
        Assert.Equal("SELECT * FROM \"genres; DELETE FROM genres\"", Assert.Single(await _audit.GetRecentAsync(10, Token)).Start.SqlText);
    }

    [Fact]
    public async Task GetSchemaReturnsAllObjectsAsJson()
    {
        await _store.SetExposedAsync(_chinook, isExposed: true, Token);

        string json = await CreateGateway().GetSchemaAsync(Caller, "chinook.db", Token);

        using JsonDocument document = JsonDocument.Parse(json);
        Assert.Equal(11, document.RootElement.GetProperty("objects").GetArrayLength());
        Assert.Equal(11, Assert.Single(await _audit.GetRecentAsync(10, Token)).Outcome?.RowsReturned);
    }

    private AgentGateway CreateGateway(AgentLimits? limits = null)
    {
        return new AgentGateway(_store, [new SqliteProvider()], _audit, limits ?? AgentLimits.Default, TimeProvider.System);
    }
}