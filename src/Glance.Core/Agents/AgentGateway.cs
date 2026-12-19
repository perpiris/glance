using System.Data.Common;
using System.Diagnostics;

using Glance.Core.Providers;
using Glance.Core.Query;
using Glance.Core.Settings;

namespace Glance.Core.Agents;

/// <summary>
/// What agents can do with the databases. Each call goes to the audit log before it runs.
/// </summary>
/// <remarks>
/// Agents see only the connections that the user exposed in the app. All connections are read-only at the connection
/// level: the provider makes the database engine refuse writes. Nothing here checks the SQL text for writes.
/// </remarks>
public sealed class AgentGateway(
    ConnectionStore connections, IReadOnlyList<IDatabaseProvider> providers, AuditLog audit, AgentLimits limits, TimeProvider time)
{
    public const string ListConnectionsTool = "list_connections";
    public const string RunQueryTool = "run_query";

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

                (string _, ConnectionProfile profile) = await FindConnectionAsync(connectionName, cancellationToken);
                IDatabaseProvider provider = providers.FirstOrDefault(p => p.Id == profile.ProviderId)
                    ?? throw new AgentException($"Glance has no provider for '{profile.ProviderId}'.");
                IReadOnlyList<string> statements = provider.SplitBatches(sql);
                if (statements.Count != 1)
                {
                    throw new AgentException($"Send 1 SQL statement in each call. This text has {statements.Count}.");
                }

                AgentQueryResult result = await RunWithLimitsAsync(provider, profile, statements[0], cancellationToken);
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

    private async Task<AgentQueryResult> RunWithLimitsAsync(
        IDatabaseProvider provider, ConnectionProfile profile, string sql, CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limits.Timeout);
        await using DbConnection connection = provider.CreateConnection(profile, isReadOnly: true);
        // Some drivers, for example Microsoft.Data.Sqlite, run a query on the calling thread and do not stop it on a
        // cancel. Task.Run keeps the MCP server free to read the next message, and Interrupt stops the statement, so the
        // query has ended before the connection closes.
        Task<AgentQueryResult> query = Task.Run(() => ReadAsync(connection, sql, timeout.Token), CancellationToken.None);
        await using CancellationTokenRegistration interrupt = timeout.Token.Register(() => provider.Interrupt(connection));
        try
        {
            return await query;
        }
        catch (Exception exception) when (exception is OperationCanceledException or DbException && cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception exception) when (exception is OperationCanceledException or DbException && timeout.IsCancellationRequested)
        {
            throw new AgentException(AuditStatus.Timeout, $"The query ran longer than {limits.Timeout.TotalSeconds:0} seconds and was stopped.");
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

    private async Task<AgentQueryResult> ReadAsync(DbConnection connection, string sql, CancellationToken cancellationToken)
    {
        await connection.OpenAsync(cancellationToken);
        await using QueryResultReader reader = await QueryResultReader.ExecuteAsync(connection, sql, cancellationToken);

        // 1 row more than the limit tells if the result has more rows.
        List<object?[]> rows = [.. await reader.ReadPageAsync(limits.MaxRows + 1, cancellationToken)];
        bool isTruncated = rows.Count > limits.MaxRows;
        if (isTruncated)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        return new AgentQueryResult(reader.Columns, rows, isTruncated);
    }

    private async Task<(string Name, ConnectionProfile Profile)> FindConnectionAsync(string name, CancellationToken cancellationToken)
    {
        foreach ((string Name, ConnectionProfile Profile) connection in await GetConnectionsAsync(cancellationToken))
        {
            if (connection.Name == name)
            {
                return connection;
            }
        }

        throw new AgentException($"No connection with the name '{name}' is exposed to agents. Call {ListConnectionsTool} for the names.");
    }

    /// <summary>
    /// Returns the exposed connections with a unique name each. A second connection with the same name gets " (2)".
    /// </summary>
    private async Task<IReadOnlyList<(string Name, ConnectionProfile Profile)>> GetConnectionsAsync(CancellationToken cancellationToken)
    {
        List<(string Name, ConnectionProfile Profile)> result = [];
        HashSet<string> names = [];
        foreach (ConnectionProfile profile in await connections.GetExposedAsync(cancellationToken))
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
}