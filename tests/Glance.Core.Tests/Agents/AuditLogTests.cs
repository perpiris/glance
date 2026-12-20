using Glance.Core.Agents;
using Glance.Core.Settings;

using Microsoft.Data.Sqlite;

using Xunit;

namespace Glance.Core.Tests.Agents;

public sealed class AuditLogTests : IAppPaths, IDisposable
{
    private static readonly AgentCaller Caller = new("claude-code", "session-1");

    private readonly AuditLog _log;

    public AuditLogTests()
    {
        DataFolder = Path.Combine(Path.GetTempPath(), $"glance-tests-{Guid.NewGuid():N}");
        _log = new AuditLog(this);
    }

    public string DataFolder { get; }

    public void Dispose()
    {
        // The pool keeps audit.db open, so the folder cannot be deleted before the pool is cleared.
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(DataFolder))
        {
            Directory.Delete(DataFolder, recursive: true);
        }
    }

    [Fact]
    public async Task StartAsyncWritesARunningEntryBeforeTheCallEnds()
    {
        DateTimeOffset time = new(2026, 12, 19, 10, 30, 0, TimeSpan.Zero);
        long id = await _log.StartAsync(
            new AuditStart(time, Caller, "run_query", "chinook", "SELECT 1", "check the data"),
            TestContext.Current.CancellationToken);

        AuditEntry entry = Assert.Single(await _log.GetRecentAsync(10, TestContext.Current.CancellationToken));
        Assert.Equal(id, entry.Id);
        Assert.Equal(new AuditStart(time, Caller, "run_query", "chinook", "SELECT 1", "check the data"), entry.Start);
        Assert.Null(entry.Outcome);
    }

    [Fact]
    public async Task CompleteAsyncAddsTheResult()
    {
        long id = await _log.StartAsync(
            new AuditStart(DateTimeOffset.UtcNow, Caller, "run_query", "chinook", "DELETE FROM albums", "clean up"),
            TestContext.Current.CancellationToken);
        AuditOutcome outcome = new(AuditStatus.Blocked, TimeSpan.FromMilliseconds(12), null, false, "Blocked.");

        await _log.CompleteAsync(id, outcome, TestContext.Current.CancellationToken);

        Assert.Equal(outcome, Assert.Single(await _log.GetRecentAsync(10, TestContext.Current.CancellationToken)).Outcome);
    }

    [Fact]
    public async Task GetRecentAsyncReturnsTheNewestFirst()
    {
        foreach (string tool in (string[])["list_connections", "run_query", "run_query"])
        {
            await _log.StartAsync(new AuditStart(DateTimeOffset.UtcNow, Caller, tool, null, null, null), TestContext.Current.CancellationToken);
        }

        IReadOnlyList<AuditEntry> entries = await _log.GetRecentAsync(2, TestContext.Current.CancellationToken);

        Assert.Equal([3L, 2L], entries.Select(e => e.Id));
    }

    [Fact]
    public async Task TheLogUsesWalModeSoTheAppCanReadWhileTheServerWrites()
    {
        await _log.GetRecentAsync(1, TestContext.Current.CancellationToken);

        await using SqliteConnection connection = new($"Data Source={Path.Combine(DataFolder, "audit.db")}");
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode";
        Assert.Equal("wal", await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AReadOnlyLogWithoutAFileHasNoEntriesAndCreatesNothing()
    {
        AuditLog readOnly = new(this, isReadOnly: true);

        Assert.Empty(await readOnly.GetRecentAsync(10, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(Path.Combine(DataFolder, "audit.db")));
    }

    [Fact]
    public async Task AReadOnlyLogReadsTheEntriesButCannotWrite()
    {
        await _log.StartAsync(new AuditStart(DateTimeOffset.UtcNow, Caller, "run_query", "chinook", "SELECT 1", "test"), TestContext.Current.CancellationToken);
        AuditLog readOnly = new(this, isReadOnly: true);

        Assert.Single(await readOnly.GetRecentAsync(10, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<SqliteException>(() => readOnly.StartAsync(
            new AuditStart(DateTimeOffset.UtcNow, Caller, "run_query", "chinook", "DELETE FROM audit", "change the log"),
            TestContext.Current.CancellationToken));
    }
}