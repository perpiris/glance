using System.Data.Common;

using Glance.Core.Agents;
using Glance.Core.Providers;
using Glance.Core.Schema;
using Glance.Core.Settings;
using Glance.Providers.SqlServer;

using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;

using Xunit;

namespace Glance.Providers.Tests.SqlServer;

/// <summary>
/// Agent access to GlanceSample through the read-only login glance_agent. The tests are skipped without a server.
/// </summary>
public sealed class SqlServerAgentTests : IAppPaths, IDisposable
{
    private static readonly AgentCaller Caller = new("claude-code", "session-1");

    private readonly MemoryCredentialStore _credentials = new();
    private readonly ConnectionStore _store;
    private readonly AuditLog _audit;

    public SqlServerAgentTests()
    {
        DataFolder = Path.Combine(Path.GetTempPath(), $"glance-tests-{Guid.NewGuid():N}");
        _store = new ConnectionStore(this);
        _audit = new AuditLog(this);
    }

    public string DataFolder { get; }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        // The audit log is a SQLite database in the folder.
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(DataFolder))
        {
            Directory.Delete(DataFolder, recursive: true);
        }
    }

    [Fact]
    public async Task TheAgentLoginReadsTheDataAndSeesMaskedValues()
    {
        AgentGateway gateway = await ExposeAsync(SqlServerTestServer.Agent);

        AgentQueryResult result = await gateway.RunQueryAsync(
            Caller, "GlanceSample", "SELECT Email, Phone FROM sales.Customers WHERE CustomerId = 1;", "Test the masks", Token);

        Assert.Equal(["cXXX@XXXX.com", "XXX-XXX-7919"], result.Rows[0]);
    }

    [Fact]
    public async Task AWriteOfTheAgentIsBlocked()
    {
        AgentGateway gateway = await ExposeAsync(SqlServerTestServer.Agent);

        AgentException exception = await Assert.ThrowsAsync<AgentException>(() => gateway.RunQueryAsync(
            Caller, "GlanceSample", "DELETE FROM sales.Customers;", "Test a write", Token));

        Assert.Equal(AuditStatus.Blocked, exception.Status);
    }

    [Fact]
    public async Task ALoginThatCanWriteIsBlockedBeforeTheQueryRuns()
    {
        AgentGateway gateway = await ExposeAsync(new AgentLogin("sa", new SqlConnectionStringBuilder(SqlServerTestServer.ConnectionString).Password));

        AgentException exception = await Assert.ThrowsAsync<AgentException>(() => gateway.RunQueryAsync(
            Caller, "GlanceSample", "SELECT 1;", "Test the permission check", Token));

        Assert.Equal(AuditStatus.Blocked, exception.Status);
        Assert.Contains("can change data", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AConnectionWithoutAnAgentLoginIsBlocked()
    {
        AgentGateway gateway = await ExposeAsync(login: null);

        AgentException exception = await Assert.ThrowsAsync<AgentException>(() => gateway.ListTablesAsync(Caller, "GlanceSample", Token));

        Assert.Equal(AuditStatus.Blocked, exception.Status);
        Assert.Contains("No read-only login", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheTableToolsUseTheSchema()
    {
        AgentGateway gateway = await ExposeAsync(SqlServerTestServer.Agent);

        IReadOnlyList<SchemaObject> tables = await gateway.ListTablesAsync(Caller, "GlanceSample", Token);
        AgentQueryResult rows = await gateway.SampleRowsAsync(Caller, "GlanceSample", "sales", "Customers", 2, Token);
        AgentException exception = await Assert.ThrowsAsync<AgentException>(
            () => gateway.SampleRowsAsync(Caller, "GlanceSample", "", "Customers", 2, Token));

        Assert.Contains(new SchemaObject("Customers", SchemaObjectKind.Table, "sales"), tables);
        Assert.Equal(2, rows.Rows.Count);
        Assert.Contains("Give the schema of 'Customers' too", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task VerifyReadOnlyAsyncAcceptsTheAgentLogin()
    {
        SqlServerProvider provider = new();
        await using DbConnection connection = await SqlServerTestServer.OpenAsync(
            SqlServerTestServer.With(SqlServerTestServer.Agent.Login, SqlServerTestServer.Agent.Password));

        await provider.VerifyReadOnlyAsync(connection, Token);
    }

    /// <summary>
    /// A member of db_datareader with 1 more grant: INSERT on 1 table.
    /// </summary>
    [Fact]
    public async Task VerifyReadOnlyAsyncFindsAWriteGrantOnATable()
    {
        await using DbConnection admin = await SqlServerTestServer.OpenAsync();
        string login = $"glance_test_{Guid.NewGuid():N}";
        const string password = "Glance-Test-2026!";
        await RunAsync(admin, $"""
            CREATE LOGIN [{login}] WITH PASSWORD = N'{password}', CHECK_POLICY = OFF;
            CREATE USER [{login}] FOR LOGIN [{login}];
            ALTER ROLE db_datareader ADD MEMBER [{login}];
            GRANT INSERT ON sales.Orders TO [{login}];
            """);
        try
        {
            ReadOnlyAccessException exception;
            await using (DbConnection connection = await SqlServerTestServer.OpenAsync(SqlServerTestServer.With(login, password)))
            {
                exception = await Assert.ThrowsAsync<ReadOnlyAccessException>(() => new SqlServerProvider().VerifyReadOnlyAsync(connection, Token));
            }

            Assert.Contains("INSERT on object [sales].[Orders]", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            // The pool keeps the connection of the login open, and an open session stops DROP LOGIN.
            SqlConnection.ClearAllPools();
            await RunAsync(admin, $"DROP USER [{login}]; DROP LOGIN [{login}];");
        }
    }

    private static async Task RunAsync(DbConnection connection, string sql)
    {
        await using DbCommand command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(Token);
    }

    /// <summary>
    /// Exposes GlanceSample with the agent login, or without one, and returns a gateway with the SQL Server provider.
    /// Skips the test if the server is not available.
    /// </summary>
    private async Task<AgentGateway> ExposeAsync(AgentLogin? login)
    {
        await (await SqlServerTestServer.OpenAsync()).DisposeAsync();

        ConnectionProfile profile = SqlServerTestServer.Sample;
        if (login is not null)
        {
            _credentials.SaveAgentLogin(profile, login);
        }

        await _store.SetExposedAsync(profile, isExposed: true, Token);
        return new AgentGateway(_store, [new SqlServerProvider(_credentials)], _audit, AgentLimits.Default, TimeProvider.System);
    }
}