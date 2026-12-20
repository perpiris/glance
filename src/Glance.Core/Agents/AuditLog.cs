using System.Globalization;

using Glance.Core.Settings;

using Microsoft.Data.Sqlite;

namespace Glance.Core.Agents;

/// <summary>
/// The log of all agent calls: <c>audit.db</c> in <see cref="IAppPaths.DataFolder"/>. It stores no result data, only
/// the number of rows.
/// </summary>
/// <remarks>
/// <see cref="StartAsync"/> writes an entry before the call runs, and <see cref="CompleteAsync"/> adds the result after
/// it, so a crash or a hang is in the log too. The database uses WAL mode, so the app can read the log while
/// <c>glance-mcp.exe</c> writes to it.
/// </remarks>
public sealed class AuditLog
{
    private readonly string _path;
    private readonly string _connectionString;
    private readonly bool _isReadOnly;
    private bool _isCreated;

    /// <param name="paths">The folders of the app.</param>
    /// <param name="isReadOnly">
    /// If <see langword="true"/>, the log only reads, as the app does: the connection refuses writes, and a log that does
    /// not exist yet has no entries.
    /// </param>
    public AuditLog(IAppPaths paths, bool isReadOnly = false)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _path = Path.Combine(paths.DataFolder, "audit.db");
        _isReadOnly = isReadOnly;
        if (!isReadOnly)
        {
            Directory.CreateDirectory(paths.DataFolder);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _path,
            Mode = isReadOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
        }.ConnectionString;
    }

    /// <summary>
    /// Writes a new entry with the status <see cref="AuditStatus.Running"/>.
    /// </summary>
    /// <returns>The id of the entry, for <see cref="CompleteAsync"/>.</returns>
    public async Task<long> StartAsync(AuditStart start, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(start);

        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO audit (timestamp, agent_name, session_id, connection_name, tool, sql_text, purpose, status)
            VALUES ($timestamp, $agent, $session, $connection, $tool, $sql, $purpose, $status)
            RETURNING id
            """;
        command.Parameters.AddWithValue("$timestamp", start.Timestamp.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$agent", start.Caller.AgentName);
        command.Parameters.AddWithValue("$session", start.Caller.SessionId);
        command.Parameters.AddWithValue("$connection", (object?)start.ConnectionName ?? DBNull.Value);
        command.Parameters.AddWithValue("$tool", start.Tool);
        command.Parameters.AddWithValue("$sql", (object?)start.SqlText ?? DBNull.Value);
        command.Parameters.AddWithValue("$purpose", (object?)start.Purpose ?? DBNull.Value);
        command.Parameters.AddWithValue("$status", ToText(AuditStatus.Running));
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>
    /// Adds the result to the entry that <see cref="StartAsync"/> wrote.
    /// </summary>
    public async Task CompleteAsync(long id, AuditOutcome outcome, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            UPDATE audit
            SET duration_ms = $duration, rows_returned = $rows, truncated = $truncated, status = $status, error_message = $error
            WHERE id = $id
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$duration", (long)outcome.Duration.TotalMilliseconds);
        command.Parameters.AddWithValue("$rows", (object?)outcome.RowsReturned ?? DBNull.Value);
        command.Parameters.AddWithValue("$truncated", outcome.IsTruncated ? 1 : 0);
        command.Parameters.AddWithValue("$status", ToText(outcome.Status));
        command.Parameters.AddWithValue("$error", (object?)outcome.ErrorMessage ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Returns the newest entries, newest first.
    /// </summary>
    public async Task<IReadOnlyList<AuditEntry>> GetRecentAsync(int maxEntries, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEntries);

        // No agent has called Glance yet. A read-only log does not create the file.
        if (_isReadOnly && !File.Exists(_path))
        {
            return [];
        }

        await using SqliteConnection connection = await OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, timestamp, agent_name, session_id, connection_name, tool, sql_text, purpose,
                   status, duration_ms, rows_returned, truncated, error_message
            FROM audit
            ORDER BY id DESC
            LIMIT $max
            """;
        command.Parameters.AddWithValue("$max", maxEntries);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        List<AuditEntry> entries = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            AuditStart start = new(
                DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture),
                new AgentCaller(reader.GetString(2), reader.GetString(3)),
                reader.GetString(5),
                GetNullableString(reader, 4),
                GetNullableString(reader, 6),
                GetNullableString(reader, 7));
            AuditStatus status = Enum.Parse<AuditStatus>(reader.GetString(8), ignoreCase: true);
            AuditOutcome? outcome = status == AuditStatus.Running
                ? null
                : new AuditOutcome(
                    status,
                    TimeSpan.FromMilliseconds(reader.GetInt64(9)),
                    reader.IsDBNull(10) ? null : reader.GetInt32(10),
                    reader.GetInt64(11) != 0,
                    GetNullableString(reader, 12));
            entries.Add(new AuditEntry(reader.GetInt64(0), start, outcome));
        }

        return entries;
    }

    private static string? GetNullableString(SqliteDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static string ToText(AuditStatus status)
    {
        return status.ToString().ToLowerInvariant();
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        SqliteConnection connection = new(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            if (!_isReadOnly)
            {
                await CreateAsync(connection, cancellationToken);
            }

            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private async Task CreateAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        if (_isCreated)
        {
            return;
        }

        // The parameters column stays empty until a tool takes SQL parameters. It is in the table now, so the
        // format of audit.db does not change later.
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
                PRAGMA journal_mode = WAL;
                CREATE TABLE IF NOT EXISTS audit (
                    id INTEGER PRIMARY KEY,
                    timestamp TEXT NOT NULL,
                    duration_ms INTEGER,
                    agent_name TEXT NOT NULL,
                    session_id TEXT NOT NULL,
                    connection_name TEXT,
                    tool TEXT NOT NULL,
                    sql_text TEXT,
                    parameters TEXT,
                    purpose TEXT,
                    rows_returned INTEGER,
                    truncated INTEGER NOT NULL DEFAULT 0,
                    status TEXT NOT NULL,
                    error_message TEXT
                );
                """;
        await command.ExecuteNonQueryAsync(cancellationToken);
        _isCreated = true;
    }
}