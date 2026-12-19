using System.Data.Common;

using Glance.Core.Providers;
using Glance.Core.Query;
using Glance.Providers.Sqlite;

using Microsoft.Data.Sqlite;

using Xunit;

namespace Glance.Providers.Tests.Query;

public sealed class TransactionTests : IDisposable
{
    private readonly SqliteProvider _provider = new();
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"glance-tests-{Guid.NewGuid():N}.db");
    private readonly ConnectionProfile _profile;

    public TransactionTests()
    {
        _profile = new ConnectionProfile("test.db", "sqlite", _path);
        // Mode=ReadWrite does not create a file, so the test creates the database first.
        using SqliteConnection create = new($"Data Source={_path}");
        create.Open();
        using SqliteCommand command = create.CreateCommand();
        command.CommandText = "CREATE TABLE t (a INTEGER)";
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }

    [Fact]
    public async Task ARollbackUndoesAllBatchesOfTheTransaction()
    {
        await using DbConnection connection = await OpenAsync();
        await using (DbTransaction transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            await RunAsync(connection, transaction, "INSERT INTO t VALUES (1); INSERT INTO t VALUES (2);");
            Assert.Equal(2L, await CountAsync(connection, transaction));
            await transaction.RollbackAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(0L, await CountAsync(connection, null));
    }

    [Fact]
    public async Task ACommitKeepsTheBatches()
    {
        await using DbConnection connection = await OpenAsync();
        await using (DbTransaction transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            await RunAsync(connection, transaction, "INSERT INTO t VALUES (1)");
            await transaction.CommitAsync(TestContext.Current.CancellationToken);
        }

        await using DbConnection other = await OpenAsync();
        Assert.Equal(1L, await CountAsync(other, null));
    }

    [Fact]
    public async Task AWriteFromAnotherConnectionFailsWithALockError()
    {
        await using DbConnection first = await OpenAsync();
        await using DbTransaction transaction = await first.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await RunAsync(first, transaction, "INSERT INTO t VALUES (1)");

        await using DbConnection second = await OpenAsync();
        // The test waits 1 second, not the 5 seconds of the app. A value of 0 would wait without a limit.
        ((SqliteConnection)second).DefaultTimeout = 1;
        await using QueryRunResult run = await QueryRunner.RunAsync(
            second, _provider.SplitBatches("INSERT INTO t VALUES (2)"), TestContext.Current.CancellationToken);

        Assert.NotNull(run.Error);
        Assert.True(_provider.IsLockError(run.Error.Exception));
    }

    [Fact]
    public void ConnectionsWaitAtMostFiveSecondsForALock()
    {
        using SqliteConnection connection = (SqliteConnection)_provider.CreateConnection(_profile, isReadOnly: false);

        Assert.Equal(5, connection.DefaultTimeout);
    }

    [Fact]
    public void OtherErrorsAreNotLockErrors()
    {
        Assert.False(_provider.IsLockError(new SqliteException("no such table: x", 1)));
    }

    private async Task RunAsync(DbConnection connection, DbTransaction transaction, string sql)
    {
        await using QueryRunResult run = await QueryRunner.RunAsync(
            connection, transaction, _provider.SplitBatches(sql), TestContext.Current.CancellationToken);
        Assert.Null(run.Error);
    }

    private async Task<DbConnection> OpenAsync()
    {
        DbConnection connection = _provider.CreateConnection(_profile, isReadOnly: false);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        return connection;
    }

    private static async Task<long> CountAsync(DbConnection connection, DbTransaction? transaction)
    {
        await using QueryResultReader reader = await QueryResultReader.ExecuteAsync(
            connection, transaction, "SELECT COUNT(*) FROM t", TestContext.Current.CancellationToken);
        IReadOnlyList<object?[]> page = await reader.ReadPageAsync(1, TestContext.Current.CancellationToken);
        return (long)page[0][0]!;
    }
}