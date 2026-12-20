using System.Data.Common;

using Glance.Core.Export;
using Glance.Core.Providers;
using Glance.Core.Query;
using Glance.Core.Schema;
using Glance.Core.Settings;
using Glance.Providers.SqlServer;

using Microsoft.Data.SqlClient;

using Xunit;

namespace Glance.Providers.Tests.SqlServer;

/// <summary>
/// Tests against the GlanceSample database. The tests only read GlanceSample.
/// </summary>
public class SqlServerProviderTests
{
    private readonly SqlServerProvider _provider = new();

    [Fact]
    public async Task GetSchemaAsyncListsTablesAndViewsWithTheirSchema()
    {
        await using DbConnection connection = await SqlServerTestServer.OpenAsync();

        DatabaseSchema schema = await _provider.GetSchemaAsync(connection, TestContext.Current.CancellationToken);

        Assert.Equal(16, schema.Objects.Count);
        Assert.Equal(new SchemaObject("AppEvents", SchemaObjectKind.Table, "dbo"), schema.Objects[0]);
        Assert.Contains(new SchemaObject("vOrderSummary", SchemaObjectKind.View, "sales"), schema.Objects);
        Assert.Contains(new SchemaObject("EmployeesHistory", SchemaObjectKind.Table, "hr"), schema.Objects);
        Assert.Equal(
            schema.Objects.OrderBy(o => o.Schema, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.Name, StringComparer.OrdinalIgnoreCase),
            schema.Objects);
    }

    [Fact]
    public async Task GetObjectDetailsAsyncReadsColumnsTypesAndACompositeKey()
    {
        await using DbConnection connection = await SqlServerTestServer.OpenAsync();

        ObjectDetails details = await _provider.GetObjectDetailsAsync(
            connection, new SchemaObject("OrderLines", SchemaObjectKind.Table, "sales"), TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                new ColumnInfo("OrderId", "bigint", false, 1),
                new ColumnInfo("LineNumber", "smallint", false, 2),
                new ColumnInfo("ProductId", "int", false, 0),
                new ColumnInfo("Quantity", "int", false, 0),
                new ColumnInfo("UnitPrice", "money", false, 0),
                new ColumnInfo("Discount", "decimal(4, 3)", false, 0),
                new ColumnInfo("LineTotal", "decimal(19, 4)", true, 0),
            ],
            details.Columns);
        Assert.Equal(["sales.Orders.OrderId"], details.GetReferences("OrderId"));
        Assert.Equal(["inventory.Products.ProductId"], details.GetReferences("ProductId"));
        Assert.Equal(["IX_OrderLines_ProductId", "PK_OrderLines"], details.Indexes.Select(i => i.Name));
        Assert.Equal(["trg_OrderLines_Total"], details.Triggers);
    }

    [Fact]
    public async Task GetObjectDetailsAsyncWritesTheSizesOfTheTypes()
    {
        await using DbConnection connection = await SqlServerTestServer.OpenAsync();

        ObjectDetails details = await _provider.GetObjectDetailsAsync(
            connection, new SchemaObject("TypeSamples", SchemaObjectKind.Table), TestContext.Current.CancellationToken);

        Dictionary<string, string> types = details.Columns.ToDictionary(c => c.Name, c => c.DataType);
        Assert.Equal("decimal(38, 10)", types["DecimalValue"]);
        Assert.Equal("time(7)", types["TimeValue"]);
        Assert.Equal("char(10)", types["CharValue"]);
        Assert.Equal("varchar(max)", types["VarCharMaxValue"]);
        Assert.Equal("nchar(10)", types["NCharValue"]);
        Assert.Equal("nvarchar(max)", types["NVarCharMaxValue"]);
        Assert.Equal("binary(8)", types["BinaryValue"]);
        Assert.Equal("vector(3)", types["VectorValue"]);
        Assert.Equal("json", types["JsonValue"]);
        Assert.Equal("geography", types["GeographyValue"]);
        Assert.Equal("rowversion", types["RowVersionValue"]);
    }

    [Fact]
    public async Task GetObjectDetailsAsyncReadsASelfReferenceAndAnAliasType()
    {
        await using DbConnection connection = await SqlServerTestServer.OpenAsync();

        ObjectDetails details = await _provider.GetObjectDetailsAsync(
            connection, new SchemaObject("Employees", SchemaObjectKind.Table, "hr"), TestContext.Current.CancellationToken);

        Assert.Equal(["hr.Employees.EmployeeId"], details.GetReferences("ManagerId"));
        Assert.Equal("Email", details.Columns.Single(c => c.Name == "Email").DataType);
        Assert.Contains(details.Columns, c => c.Name == "ValidFrom");
    }

    [Fact]
    public async Task GetObjectDetailsAsyncReadsTheIndexAndTriggerOfAView()
    {
        await using DbConnection connection = await SqlServerTestServer.OpenAsync();

        ObjectDetails stock = await _provider.GetObjectDetailsAsync(
            connection, new SchemaObject("vProductStock", SchemaObjectKind.View, "inventory"), TestContext.Current.CancellationToken);
        ObjectDetails employees = await _provider.GetObjectDetailsAsync(
            connection, new SchemaObject("vActiveEmployees", SchemaObjectKind.View, "hr"), TestContext.Current.CancellationToken);

        IndexInfo index = Assert.Single(stock.Indexes);
        Assert.Equal(("IX_vProductStock", true), (index.Name, index.IsUnique));
        Assert.Equal(["ProductId"], index.Columns);
        Assert.Equal(["trg_vActiveEmployees_Delete"], employees.Triggers);
    }

    [Fact]
    public async Task GetObjectDetailsAsyncReadsNamesThatNeedQuoting()
    {
        await using DbConnection connection = await SqlServerTestServer.OpenAsync();

        ObjectDetails details = await _provider.GetObjectDetailsAsync(
            connection, new SchemaObject("Odd Names", SchemaObjectKind.Table, "dbo"), TestContext.Current.CancellationToken);

        Assert.Equal(["Column With Spaces", "select", "semi;colon", "bracket]s", "ünïcödé"], details.Columns.Select(c => c.Name));
        Assert.Empty(details.Indexes);
    }

    [Fact]
    public async Task GetObjectDetailsAsyncReturnsNothingForAMissingObject()
    {
        await using DbConnection connection = await SqlServerTestServer.OpenAsync();

        ObjectDetails details = await _provider.GetObjectDetailsAsync(
            connection, new SchemaObject("nothing", SchemaObjectKind.Table), TestContext.Current.CancellationToken);

        Assert.Empty(details.Columns);
        Assert.Equal("", await _provider.GetDdlAsync(connection, new SchemaObject("nothing", SchemaObjectKind.Table), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetDdlAsyncWritesTheTableItsIndexesAndTriggers()
    {
        await using DbConnection connection = await SqlServerTestServer.OpenAsync();

        string ddl = await _provider.GetDdlAsync(connection, new SchemaObject("Products", SchemaObjectKind.Table, "inventory"), TestContext.Current.CancellationToken);

        Assert.StartsWith("CREATE TABLE [inventory].[Products]", ddl, StringComparison.Ordinal);
        Assert.Contains("[ProductId] int IDENTITY(1, 1) NOT NULL", ddl, StringComparison.Ordinal);
        Assert.Contains("[Margin] AS ([Price]-[Cost]) PERSISTED", ddl, StringComparison.Ordinal);
        Assert.Contains("[RowGuid] uniqueidentifier ROWGUIDCOL NOT NULL CONSTRAINT [DF_Products_RowGuid] DEFAULT (newsequentialid())", ddl, StringComparison.Ordinal);
        Assert.Contains("CONSTRAINT [PK_Products] PRIMARY KEY CLUSTERED ([ProductId] ASC)", ddl, StringComparison.Ordinal);
        Assert.Contains("CONSTRAINT [FK_Products_Categories] FOREIGN KEY ([CategoryId]) REFERENCES [inventory].[Categories] ([CategoryId])", ddl, StringComparison.Ordinal);
        Assert.Contains("CREATE NONCLUSTERED INDEX [IX_Products_Active] ON [inventory].[Products] ([Name] ASC) WHERE ([Discontinued]=(0));", ddl, StringComparison.Ordinal);
        Assert.Contains("CREATE NONCLUSTERED INDEX [IX_Products_CategoryId] ON [inventory].[Products] ([CategoryId] ASC) INCLUDE ([Name], [Price]);", ddl, StringComparison.Ordinal);
        Assert.Equal(3, _provider.SplitBatches(ddl).Count);
    }

    [Fact]
    public async Task GetDdlAsyncWritesTemporalTablesAndMasks()
    {
        await using DbConnection connection = await SqlServerTestServer.OpenAsync();

        string employees = await _provider.GetDdlAsync(connection, new SchemaObject("Employees", SchemaObjectKind.Table, "hr"), TestContext.Current.CancellationToken);
        string customers = await _provider.GetDdlAsync(connection, new SchemaObject("Customers", SchemaObjectKind.Table, "sales"), TestContext.Current.CancellationToken);

        Assert.Contains("[ValidFrom] datetime2(7) GENERATED ALWAYS AS ROW START HIDDEN NOT NULL", employees, StringComparison.Ordinal);
        Assert.Contains("PERIOD FOR SYSTEM_TIME ([ValidFrom], [ValidTo])", employees, StringComparison.Ordinal);
        Assert.Contains("WITH (SYSTEM_VERSIONING = ON (HISTORY_TABLE = [hr].[EmployeesHistory]));", employees, StringComparison.Ordinal);
        Assert.Contains("[Email] [dbo].[Email] MASKED WITH (FUNCTION = 'email()') NOT NULL", customers, StringComparison.Ordinal);
        Assert.Contains("[LoyaltyCode] varchar(20) SPARSE NULL", customers, StringComparison.Ordinal);
    }

    /// <summary>
    /// Runs the SQL export of GlanceSample in a new, empty database, batch after batch in 1 pass, then compares the
    /// DDL and the details of the copy with GlanceSample. The copy is dropped at the end.
    /// </summary>
    [Fact]
    public async Task TheSqlExportMakesTheSameObjectsInAnEmptyDatabase()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using DbConnection source = await SqlServerTestServer.OpenAsync();
        IReadOnlyList<ExportedObject> original = await SchemaExport.ReadAsync(_provider, source, cancellationToken);
        string script = SchemaExport.ToSql("GlanceSample", original);

        string copyName = $"GlanceDdlCopy_{Guid.NewGuid():N}";
        await RunAsync(source, $"CREATE DATABASE [{copyName}];", cancellationToken);
        try
        {
            await using DbConnection copy = await SqlServerTestServer.OpenAsync(SqlServerTestServer.With(database: copyName));
            // The DDL of a table or view does not make schemas, types or sequences.
            await RunAsync(copy, "CREATE SCHEMA hr;", cancellationToken);
            await RunAsync(copy, "CREATE SCHEMA inventory;", cancellationToken);
            await RunAsync(copy, "CREATE SCHEMA sales;", cancellationToken);
            await RunAsync(copy, "CREATE TYPE dbo.Email FROM nvarchar(254) NOT NULL;", cancellationToken);
            await RunAsync(copy, "CREATE SEQUENCE sales.InvoiceNumber AS int START WITH 100001;", cancellationToken);

            foreach (string batch in _provider.SplitBatches(script))
            {
                await RunAsync(copy, batch, cancellationToken);
            }

            IReadOnlyList<ExportedObject> copied = await SchemaExport.ReadAsync(_provider, copy, cancellationToken);
            Assert.Equal(original.Select(o => o.Ddl), copied.Select(o => o.Ddl));
            Assert.Equal(SchemaExport.ToJson("GlanceSample", original), SchemaExport.ToJson("GlanceSample", copied));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await RunAsync(source, $"ALTER DATABASE [{copyName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{copyName}];", CancellationToken.None);
        }
    }

    [Fact]
    public async Task GetDdlAsyncWritesOnlyACommentForAHistoryTable()
    {
        await using DbConnection connection = await SqlServerTestServer.OpenAsync();

        string ddl = await _provider.GetDdlAsync(connection, new SchemaObject("EmployeesHistory", SchemaObjectKind.Table, "hr"), TestContext.Current.CancellationToken);

        Assert.Equal("-- [hr].[EmployeesHistory] is the history table of [hr].[Employees]. The DDL of [hr].[Employees] creates it.", ddl);
    }

    /// <summary>
    /// GlanceSample has every column type, also the CLR types (<c>hierarchyid</c>, <c>geography</c>, <c>geometry</c>).
    /// </summary>
    [Fact]
    public async Task TheQueryReaderReadsEveryTableAndView()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using DbConnection connection = await SqlServerTestServer.OpenAsync();

        foreach (SchemaObject schemaObject in (await _provider.GetSchemaAsync(connection, cancellationToken)).Objects)
        {
            string name = $"{_provider.QuoteIdentifier(schemaObject.Schema!)}.{_provider.QuoteIdentifier(schemaObject.Name)}";
            await using QueryResultReader reader = await QueryResultReader.ExecuteAsync(connection, $"SELECT * FROM {name};", cancellationToken);
            Assert.NotNull(await reader.ReadPageAsync(1000, cancellationToken));
        }
    }

    [Fact]
    public async Task TheQueryReaderReadsAClrTypeAsBytesAndABigDecimalAsText()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using DbConnection connection = await SqlServerTestServer.OpenAsync();

        await using QueryResultReader reader = await QueryResultReader.ExecuteAsync(
            connection, "SELECT HierarchyIdValue, DecimalValue FROM dbo.TypeSamples WHERE Id IN (1, 2) ORDER BY Id;", cancellationToken);
        IReadOnlyList<object?[]> rows = await reader.ReadPageAsync(10, cancellationToken);

        Assert.Equal(Convert.FromHexString("5B40"), rows[0][0]);
        Assert.Equal(12345.6789012345m, rows[0][1]);
        Assert.Equal("9999999999999999999999999999.9999999999", rows[1][1]);
    }

    [Fact]
    public void CreateProfileMakesAConnectionStringWithoutAPassword()
    {
        ConnectionProfile profile = SqlServerProvider.CreateProfile("127.0.0.1,14330", "GlanceSample", "sa", trustServerCertificate: true);

        Assert.Equal("GlanceSample (127.0.0.1,14330)", profile.Name);
        Assert.Equal(SqlServerProvider.ProviderId, profile.ProviderId);
        Assert.Equal("Data Source=127.0.0.1,14330;Initial Catalog=GlanceSample;User ID=sa;Trust Server Certificate=True", profile.DataSource);
        Assert.Equal("localhost", SqlServerProvider.CreateProfile("localhost", "", "sa", trustServerCertificate: false).Name);
    }

    [Fact]
    public async Task CreateConnectionUsesThePasswordOfTheCredentialStore()
    {
        SqlConnectionStringBuilder sample = new(SqlServerTestServer.ConnectionString);
        ConnectionProfile profile = SqlServerProvider.CreateProfile(sample.DataSource, sample.InitialCatalog, sample.UserID, trustServerCertificate: true);
        MemoryCredentialStore credentials = new();
        credentials.SavePassword(profile, sample.Password);

        await using DbConnection connection = await SqlServerTestServer.OpenAsync(profile, new SqlServerProvider(credentials));

        Assert.Equal(System.Data.ConnectionState.Open, connection.State);
    }

    [Fact]
    public void CreateConnectionRefusesAReadOnlyConnectionWithoutAnAgentLogin()
    {
        Assert.Throws<ReadOnlyAccessException>(() => _provider.CreateConnection(SqlServerTestServer.Sample, isReadOnly: true));
    }

    [Fact]
    public void CreateConnectionUsesTheAgentLoginForAReadOnlyConnection()
    {
        MemoryCredentialStore credentials = new();
        credentials.SavePassword(SqlServerTestServer.Sample, "password-of-the-user");
        credentials.SaveAgentLogin(SqlServerTestServer.Sample, SqlServerTestServer.Agent);

        using DbConnection connection = new SqlServerProvider(credentials).CreateConnection(SqlServerTestServer.Sample, isReadOnly: true);

        SqlConnectionStringBuilder builder = new(connection.ConnectionString);
        Assert.Equal(SqlServerTestServer.Agent.Login, builder.UserID);
        Assert.Equal(SqlServerTestServer.Agent.Password, builder.Password);
        Assert.False(builder.IntegratedSecurity);
    }

    [Fact]
    public async Task IsReadOnlyErrorKnowsAWriteThatTheLoginCannotDo()
    {
        await using DbConnection connection = await SqlServerTestServer.OpenAsync(SqlServerTestServer.With("glance_agent", "Glance-Agent-2026!"));

        DbException exception = await Assert.ThrowsAnyAsync<DbException>(
            () => RunAsync(connection, "DELETE FROM sales.Orders WHERE OrderId = 1;", TestContext.Current.CancellationToken));

        Assert.True(_provider.IsReadOnlyError(exception));
        Assert.False(_provider.IsLockError(exception));
    }

    [Fact]
    public async Task IsLockErrorKnowsALockTimeout()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using DbConnection holder = await SqlServerTestServer.OpenAsync();
        await using DbConnection waiter = await SqlServerTestServer.OpenAsync();
        await using DbTransaction transaction = await holder.BeginTransactionAsync(cancellationToken);
        await using (DbCommand update = holder.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = "UPDATE inventory.Warehouses SET Name = Name WHERE WarehouseCode = 'ATH';";
            await update.ExecuteNonQueryAsync(cancellationToken);
        }

        DbException exception = await Assert.ThrowsAnyAsync<DbException>(
            () => RunAsync(waiter, "SET LOCK_TIMEOUT 100; SELECT Name FROM inventory.Warehouses WHERE WarehouseCode = 'ATH';", cancellationToken));

        Assert.True(_provider.IsLockError(exception));
        await transaction.RollbackAsync(cancellationToken);
    }

    [Fact]
    public async Task ACancelStopsARunningStatement()
    {
        await using DbConnection connection = await SqlServerTestServer.OpenAsync();
        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancel.CancelAfter(TimeSpan.FromMilliseconds(300));
        DateTime started = DateTime.UtcNow;

        await Assert.ThrowsAnyAsync<Exception>(() => RunAsync(connection, "EXEC dbo.usp_Slow @Seconds = 30;", cancel.Token));

        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(10));
    }

    private static async Task RunAsync(DbConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using DbCommand command = connection.CreateCommand();
        command.CommandText = sql;
        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.NextResultAsync(cancellationToken))
        {
        }
    }
}

/// <summary>
/// Keeps the passwords and agent logins in memory, in place of the Windows Credential Manager.
/// </summary>
internal sealed class MemoryCredentialStore : ICredentialStore
{
    private readonly Dictionary<ConnectionProfile, string> _passwords = [];
    private readonly Dictionary<ConnectionProfile, AgentLogin> _agentLogins = [];

    public string? GetPassword(ConnectionProfile profile)
    {
        return _passwords.GetValueOrDefault(profile);
    }

    public void SavePassword(ConnectionProfile profile, string password)
    {
        _passwords[profile] = password;
    }

    public void DeletePassword(ConnectionProfile profile)
    {
        _passwords.Remove(profile);
    }

    public AgentLogin? GetAgentLogin(ConnectionProfile profile)
    {
        return _agentLogins.GetValueOrDefault(profile);
    }

    public void SaveAgentLogin(ConnectionProfile profile, AgentLogin login)
    {
        _agentLogins[profile] = login;
    }

    public void DeleteAgentLogin(ConnectionProfile profile)
    {
        _agentLogins.Remove(profile);
    }
}