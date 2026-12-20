using System.Data.Common;

using Glance.Core.Schema;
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
    /// Runs the DDL of every table and view of GlanceSample in a new, empty database, then compares the DDL of the copy
    /// with the DDL of GlanceSample. The copy is dropped at the end.
    /// </summary>
    [Fact]
    public async Task GetDdlAsyncMakesTheSameObjectsInAnEmptyDatabase()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using DbConnection source = await SqlServerTestServer.OpenAsync();
        IReadOnlyList<SchemaObject> objects = [.. (await _provider.GetSchemaAsync(source, cancellationToken)).Objects.OrderBy(o => o.Kind)];
        Dictionary<SchemaObject, string> ddl = [];
        foreach (SchemaObject schemaObject in objects)
        {
            ddl[schemaObject] = await _provider.GetDdlAsync(source, schemaObject, cancellationToken);
        }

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

            await RunAllAsync(copy, objects, ddl, cancellationToken);

            foreach (SchemaObject schemaObject in objects)
            {
                Assert.Equal(ddl[schemaObject], await _provider.GetDdlAsync(copy, schemaObject, cancellationToken));
            }
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await RunAsync(source, $"ALTER DATABASE [{copyName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{copyName}];", CancellationToken.None);
        }
    }

    [Fact]
    public void CreateConnectionRefusesAReadOnlyConnection()
    {
        Assert.Throws<NotSupportedException>(() => _provider.CreateConnection(SqlServerTestServer.Sample, isReadOnly: true));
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

    // Some objects need another object first, for example a foreign key needs its table. The method runs the DDL of
    // each object, and runs it again later if the first statement fails. A system-versioned table makes its history
    // table, so the DDL of the history table then fails with error 2714: the object exists.
    private async Task RunAllAsync(DbConnection connection, IReadOnlyList<SchemaObject> objects, Dictionary<SchemaObject, string> ddl, CancellationToken cancellationToken)
    {
        List<SchemaObject> waiting = [.. objects];
        for (int pass = 0; pass < objects.Count && waiting.Count > 0; pass++)
        {
            foreach (SchemaObject schemaObject in waiting.ToList())
            {
                IReadOnlyList<string> batches = _provider.SplitBatches(ddl[schemaObject]);
                try
                {
                    await RunAsync(connection, batches[0], cancellationToken);
                }
                catch (SqlException exception) when (exception.Number != 2714)
                {
                    continue;
                }
                catch (SqlException)
                {
                    waiting.Remove(schemaObject);
                    continue;
                }

                foreach (string batch in batches.Skip(1))
                {
                    await RunAsync(connection, batch, cancellationToken);
                }

                waiting.Remove(schemaObject);
            }
        }

        Assert.Empty(waiting);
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