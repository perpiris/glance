using System.Data.Common;
using System.Diagnostics;

using Glance.Core.Export;
using Glance.Core.Providers;
using Glance.Core.Query;
using Glance.Core.Schema;
using Glance.Core.Settings;

namespace Glance.Core.Agents;

/// <summary>
/// What agents can do with the databases. Each call goes to the audit log before it runs.
/// </summary>
/// <remarks>
/// Agents see only the connections that the user exposed in the app. All connections are read-only at the connection
/// level: the provider makes the database engine refuse writes, with a read-only mode (SQLite) or with a login that has
/// only read permissions (SQL Server). Nothing here checks the SQL text for writes.
/// </remarks>
public sealed class AgentGateway(
    ConnectionStore connections, IReadOnlyList<IDatabaseProvider> providers, AuditLog audit, AgentLimits limits, TimeProvider time)
{
    public const string ListConnectionsTool = "list_connections";
    public const string ListTablesTool = "list_tables";
    public const string DescribeTableTool = "describe_table";
    public const string SampleRowsTool = "sample_rows";
    public const string GetSchemaTool = "get_schema";
    public const string RunQueryTool = "run_query";

    /// <summary>
    /// The number of rows that <see cref="SampleRowsAsync"/> returns if the agent does not give a number.
    /// </summary>
    public const int DefaultSampleRows = 10;

    /// <summary>
    /// Returns the names of the exposed connections. The names do not contain paths or other connection details.
    /// </summary>
    public async Task<IReadOnlyList<string>> ListConnectionsAsync(AgentCaller caller, CancellationToken cancellationToken)
    {
        return await AuditAsync(
            new AuditStart(time.GetUtcNow(), caller, ListConnectionsTool, null, null, null),
            async () =>
            {
                IReadOnlyList<string> names = [.. (await GetConnectionsAsync(cancellationToken)).Select(c => c.Name)];
                return (names, names.Count, false);
            },
            cancellationToken);
    }

    /// <summary>
    /// Returns the tables and views of a connection.
    /// </summary>
    /// <exception cref="AgentException">The connection is not exposed, or the database cannot open.</exception>
    public async Task<IReadOnlyList<SchemaObject>> ListTablesAsync(AgentCaller caller, string connectionName, CancellationToken cancellationToken)
    {
        return await AuditAsync(
            new AuditStart(time.GetUtcNow(), caller, ListTablesTool, connectionName, null, null),
            async () =>
            {
                IReadOnlyList<SchemaObject> objects = await WithConnectionAsync(
                    connectionName,
                    async (provider, connection, token) => (await provider.GetSchemaAsync(connection, token)).Objects,
                    cancellationToken);
                return (objects, objects.Count, false);
            },
            cancellationToken);
    }

    /// <summary>
    /// Returns the columns, foreign keys, indexes and triggers of a table or view.
    /// </summary>
    /// <param name="caller">The agent and the session.</param>
    /// <param name="connectionName">A name from <see cref="ListConnectionsAsync"/>.</param>
    /// <param name="schemaName">The schema from <see cref="ListTablesAsync"/>, or empty for a database without schemas.</param>
    /// <param name="tableName">A name from <see cref="ListTablesAsync"/>.</param>
    /// <param name="cancellationToken">Stops the call.</param>
    /// <exception cref="AgentException">The connection is not exposed, or the table does not exist.</exception>
    public async Task<(SchemaObject Object, ObjectDetails Details)> DescribeTableAsync(
        AgentCaller caller, string connectionName, string schemaName, string tableName, CancellationToken cancellationToken)
    {
        return await AuditAsync(
            new AuditStart(time.GetUtcNow(), caller, DescribeTableTool, connectionName, null, null),
            async () =>
            {
                (SchemaObject, ObjectDetails) result = await WithConnectionAsync(
                    connectionName,
                    async (provider, connection, token) =>
                    {
                        SchemaObject table = await FindTableAsync(provider, connection, schemaName, tableName, token);
                        return (table, await provider.GetObjectDetailsAsync(connection, table, token));
                    },
                    cancellationToken);
                return (result, (int?)null, false);
            },
            cancellationToken);
    }

    /// <summary>
    /// Returns the first rows of a table or view.
    /// </summary>
    /// <param name="caller">The agent and the session.</param>
    /// <param name="connectionName">A name from <see cref="ListConnectionsAsync"/>.</param>
    /// <param name="schemaName">The schema from <see cref="ListTablesAsync"/>, or empty for a database without schemas.</param>
    /// <param name="tableName">A name from <see cref="ListTablesAsync"/>.</param>
    /// <param name="count">The number of rows, from 1 to <see cref="AgentLimits.MaxRows"/>.</param>
    /// <param name="cancellationToken">Stops the call.</param>
    /// <exception cref="AgentException">The call is not valid, or the query failed or ran too long.</exception>
    public async Task<AgentQueryResult> SampleRowsAsync(
        AgentCaller caller, string connectionName, string schemaName, string tableName, int count, CancellationToken cancellationToken)
    {
        // The log keeps the SQL that runs. Only the quote of the name is needed for it, and no database access.
        (string Name, ConnectionProfile Profile)? exposed = await TryFindConnectionAsync(connectionName, cancellationToken);
        string? sql = exposed is { } found && FindProvider(found.Profile) is { } quoting
            ? $"SELECT * FROM {QuoteName(quoting, schemaName, tableName)}"
            : null;
        return await AuditAsync(
            new AuditStart(time.GetUtcNow(), caller, SampleRowsTool, connectionName, sql, null),
            async () =>
            {
                if (count < 1 || count > limits.MaxRows)
                {
                    throw new AgentException($"The count must be from 1 to {limits.MaxRows}.");
                }

                AgentQueryResult result = await WithConnectionAsync(
                    connectionName,
                    async (provider, connection, token) =>
                    {
                        // The name must be a real table or view, so the error is clear when it is not.
                        await FindTableAsync(provider, connection, schemaName, tableName, token);
                        return await ReadAsync(connection, sql!, count, token);
                    },
                    cancellationToken);
                return (result, result.Rows.Count, result.IsTruncated);
            },
            cancellationToken);
    }

    /// <summary>
    /// Returns the whole schema as JSON, in the format of the JSON schema export of the app.
    /// </summary>
    /// <exception cref="AgentException">The connection is not exposed, or the database cannot open.</exception>
    public async Task<string> GetSchemaAsync(AgentCaller caller, string connectionName, CancellationToken cancellationToken)
    {
        return await AuditAsync(
            new AuditStart(time.GetUtcNow(), caller, GetSchemaTool, connectionName, null, null),
            async () =>
            {
                IReadOnlyList<ExportedObject> objects = await WithConnectionAsync(
                    connectionName,
                    (provider, connection, token) => SchemaExport.ReadAsync(provider, connection, token),
                    cancellationToken);
                return (SchemaExport.ToJson(connectionName, objects), objects.Count, false);
            },
            cancellationToken);
    }

    /// <summary>
    /// Runs 1 SQL statement on a read-only connection and returns at most <see cref="AgentLimits.MaxRows"/> rows.
    /// </summary>
    /// <param name="caller">The agent and the session.</param>
    /// <param name="connectionName">A name from <see cref="ListConnectionsAsync"/>.</param>
    /// <param name="sql">1 SQL statement.</param>
    /// <param name="purpose">Why the agent runs the query. It is required, and the audit log keeps it.</param>
    /// <param name="cancellationToken">Stops the query.</param>
    /// <exception cref="AgentException">The call is not valid, the query failed, was blocked or ran too long.</exception>
    public async Task<AgentQueryResult> RunQueryAsync(
        AgentCaller caller, string connectionName, string sql, string purpose, CancellationToken cancellationToken)
    {
        return await AuditAsync(
            new AuditStart(time.GetUtcNow(), caller, RunQueryTool, connectionName, sql, purpose),
            async () =>
            {
                if (string.IsNullOrWhiteSpace(purpose))
                {
                    throw new AgentException("The purpose is required. Tell why you run this query.");
                }

                if (string.IsNullOrWhiteSpace(sql))
                {
                    throw new AgentException("The SQL text is empty.");
                }

                AgentQueryResult result = await WithConnectionAsync(
                    connectionName,
                    async (provider, connection, token) =>
                    {
                        IReadOnlyList<string> statements = provider.SplitBatches(sql);
                        return statements.Count != 1
                            ? throw new AgentException($"Send 1 SQL statement in each call. This text has {statements.Count}.")
                            : await ReadAsync(connection, statements[0], limits.MaxRows, token);
                    },
                    cancellationToken);
                return (result, result.Rows.Count, result.IsTruncated);
            },
            cancellationToken);
    }

    /// <summary>
    /// Writes the audit entry, runs the call and writes its result. If the log cannot write the entry, the call does
    /// not run.
    /// </summary>
    private async Task<T> AuditAsync<T>(
        AuditStart start, Func<Task<(T Result, int? Rows, bool IsTruncated)>> call, CancellationToken cancellationToken)
    {
        long id = await audit.StartAsync(start, cancellationToken);
        Stopwatch stopwatch = Stopwatch.StartNew();
        AuditOutcome outcome = new(AuditStatus.Error, TimeSpan.Zero, null, false, "The call stopped without a result.");
        try
        {
            (T result, int? rows, bool isTruncated) = await call();
            outcome = new AuditOutcome(AuditStatus.Success, stopwatch.Elapsed, rows, isTruncated, null);
            return result;
        }
        catch (AgentException exception)
        {
            outcome = new AuditOutcome(exception.Status, stopwatch.Elapsed, null, false, exception.Message);
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = new AuditOutcome(AuditStatus.Error, stopwatch.Elapsed, null, false, "The agent cancelled the call.");
            throw;
        }
        catch (Exception exception)
        {
            outcome = new AuditOutcome(AuditStatus.Error, stopwatch.Elapsed, null, false, exception.Message);
            throw;
        }
        finally
        {
            // CancellationToken.None: a cancelled call must also get its result in the log.
            await audit.CompleteAsync(id, outcome, CancellationToken.None);
        }
    }

    /// <summary>
    /// Opens a read-only connection to an exposed database and runs the work on it, with the timeout.
    /// </summary>
    private async Task<T> WithConnectionAsync<T>(
        string connectionName, Func<IDatabaseProvider, DbConnection, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        (string _, ConnectionProfile profile) = await TryFindConnectionAsync(connectionName, cancellationToken)
            ?? throw new AgentException($"No connection with the name '{connectionName}' is exposed to agents. Call {ListConnectionsTool} for the names.");
        IDatabaseProvider provider = FindProvider(profile)
            ?? throw new AgentException($"Glance has no provider for '{profile.ProviderId}'.");

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limits.Timeout);
        await using DbConnection connection = CreateReadOnlyConnection(provider, profile);

        // Some drivers, for example Microsoft.Data.Sqlite, run a query on the calling thread and do not stop it on a
        // cancel. Task.Run keeps the MCP server free to read the next message, and Interrupt stops the statement, so the
        // work has ended before the connection closes.
        Task<T> task = Task.Run(
            async () =>
            {
                await connection.OpenAsync(timeout.Token);

                // Before each call, because the permissions of a login can change after the user exposed the database.
                await provider.VerifyReadOnlyAsync(connection, timeout.Token);
                return await work(provider, connection, timeout.Token);
            },
            CancellationToken.None);
        await using CancellationTokenRegistration interrupt = timeout.Token.Register(() => provider.Interrupt(connection));
        try
        {
            return await task;
        }
        catch (Exception exception) when (exception is OperationCanceledException or DbException && cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception exception) when (exception is OperationCanceledException or DbException && timeout.IsCancellationRequested)
        {
            throw new AgentException(AuditStatus.Timeout, $"The call ran longer than {limits.Timeout.TotalSeconds:0} seconds and was stopped.");
        }
        catch (ReadOnlyAccessException exception)
        {
            throw new AgentException(AuditStatus.Blocked, $"Blocked: {exception.Message}");
        }
        catch (DbException exception) when (provider.IsReadOnlyError(exception))
        {
            throw new AgentException(AuditStatus.Blocked, $"Blocked: Glance gives agents read-only access. {exception.Message}");
        }
        catch (DbException exception)
        {
            throw new AgentException(exception.Message);
        }
    }

    /// <summary>
    /// Reads at most <paramref name="maxRows"/> rows of 1 statement.
    /// </summary>
    private static async Task<AgentQueryResult> ReadAsync(DbConnection connection, string sql, int maxRows, CancellationToken cancellationToken)
    {
        await using QueryResultReader reader = await QueryResultReader.ExecuteAsync(connection, sql, cancellationToken);

        // 1 row more than the limit tells if the result has more rows.
        List<object?[]> rows = [.. await reader.ReadPageAsync(maxRows + 1, cancellationToken)];
        bool isTruncated = rows.Count > maxRows;
        if (isTruncated)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        return new AgentQueryResult(reader.Columns, rows, isTruncated);
    }

    private static DbConnection CreateReadOnlyConnection(IDatabaseProvider provider, ConnectionProfile profile)
    {
        try
        {
            return provider.CreateConnection(profile, isReadOnly: true);
        }
        catch (ReadOnlyAccessException exception)
        {
            throw new AgentException(AuditStatus.Blocked, $"Blocked: {exception.Message}");
        }
    }

    // The SQL must name the same object that FindTableAsync finds, so the schema is a separate argument and is never
    // read from a name with a dot.
    private static string QuoteName(IDatabaseProvider provider, string schemaName, string tableName)
    {
        string name = provider.QuoteIdentifier(tableName);
        return schemaName.Length > 0 ? $"{provider.QuoteIdentifier(schemaName)}.{name}" : name;
    }

    /// <summary>
    /// Finds a table or view by its exact schema and name, or else by its schema and name without case. An empty schema
    /// finds only objects without a schema, as in SQLite.
    /// </summary>
    private static async Task<SchemaObject> FindTableAsync(
        IDatabaseProvider provider, DbConnection connection, string schemaName, string tableName, CancellationToken cancellationToken)
    {
        IReadOnlyList<SchemaObject> objects = (await provider.GetSchemaAsync(connection, cancellationToken)).Objects;
        string? schema = schemaName.Length > 0 ? schemaName : null;
        SchemaObject? found = objects.FirstOrDefault(o => o.Schema == schema && o.Name == tableName)
            ?? objects.FirstOrDefault(o => string.Equals(o.Schema, schema, StringComparison.OrdinalIgnoreCase)
                && string.Equals(o.Name, tableName, StringComparison.OrdinalIgnoreCase));
        if (found is not null)
        {
            return found;
        }

        // The agent left out the schema of a database that has schemas.
        List<string> schemas = [.. objects
            .Where(o => o.Schema is not null && string.Equals(o.Name, tableName, StringComparison.OrdinalIgnoreCase))
            .Select(o => o.Schema!)];
        return schema is null && schemas.Count > 0
            ? throw new AgentException($"Give the schema of '{tableName}' too. The database has it in the schema {string.Join(", ", schemas)}.")
            : throw new AgentException($"The database has no table or view with the name '{tableName}'. Call {ListTablesTool} for the names.");
    }

    private IDatabaseProvider? FindProvider(ConnectionProfile profile)
    {
        return providers.FirstOrDefault(p => p.Id == profile.ProviderId);
    }

    private async Task<(string Name, ConnectionProfile Profile)?> TryFindConnectionAsync(string name, CancellationToken cancellationToken)
    {
        foreach ((string Name, ConnectionProfile Profile) connection in await GetConnectionsAsync(cancellationToken))
        {
            if (connection.Name == name)
            {
                return connection;
            }
        }

        return null;
    }

    /// <summary>
    /// Gives each exposed connection the unique name that agents use. A second connection with the same name gets " (2)".
    /// </summary>
    /// <remarks>The app uses it too, to find the database of an audit entry from its connection name.</remarks>
    public static IReadOnlyList<(string Name, ConnectionProfile Profile)> NameConnections(IReadOnlyList<ConnectionProfile> exposed)
    {
        ArgumentNullException.ThrowIfNull(exposed);

        List<(string Name, ConnectionProfile Profile)> result = [];
        HashSet<string> names = [];
        foreach (ConnectionProfile profile in exposed)
        {
            string name = profile.Name;
            for (int i = 2; !names.Add(name); i++)
            {
                name = $"{profile.Name} ({i})";
            }

            result.Add((name, profile));
        }

        return result;
    }

    private async Task<IReadOnlyList<(string Name, ConnectionProfile Profile)>> GetConnectionsAsync(CancellationToken cancellationToken)
    {
        return NameConnections(await connections.GetExposedAsync(cancellationToken));
    }
}