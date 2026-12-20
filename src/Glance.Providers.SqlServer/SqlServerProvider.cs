using System.Data.Common;
using System.Globalization;

using Glance.Core.Providers;
using Glance.Core.Schema;
using Glance.Core.Settings;

using Microsoft.Data.SqlClient;

namespace Glance.Providers.SqlServer;

/// <param name="credentials">
/// Gives the password of a connection and the agent login. If it has no password, the connection string of the profile is
/// used as it is. Without a store, the provider cannot make a read-only connection.
/// </param>
public sealed class SqlServerProvider(ICredentialStore? credentials = null) : IDatabaseProvider
{
    /// <summary>
    /// The schema of an object that has no schema in its <see cref="SchemaObject"/>.
    /// </summary>
    public const string DefaultSchema = "dbo";

    public const string ProviderId = "sqlserver";

    public string Id => ProviderId;

    /// <summary>
    /// Makes the profile of a connection with a SQL login. The profile has no password: save the password in an
    /// <see cref="ICredentialStore"/>.
    /// </summary>
    /// <param name="server">The server, for example <c>localhost</c> or <c>127.0.0.1,14330</c>.</param>
    /// <param name="database">The database, or empty for the default database of the login.</param>
    /// <param name="login">The SQL login.</param>
    /// <param name="trustServerCertificate">
    /// If <see langword="true"/>, the connection accepts a certificate that Windows does not trust, for example the
    /// self-signed certificate of a local container.
    /// </param>
    public static ConnectionProfile CreateProfile(string server, string database, string login, bool trustServerCertificate)
    {
        SqlConnectionStringBuilder builder = new()
        {
            DataSource = server,
            UserID = login,
            TrustServerCertificate = trustServerCertificate,
        };
        if (database.Length > 0)
        {
            builder.InitialCatalog = database;
        }

        string name = database.Length > 0 ? $"{database} ({server})" : server;
        return new ConnectionProfile(name, ProviderId, builder.ConnectionString);
    }

    public bool IsLockError(DbException exception)
    {
        // 1222: the lock request time-out ran out. 1205: the server chose this connection as the victim of a deadlock.
        return exception is SqlException { Number: 1222 or 1205 };
    }

    public bool IsReadOnlyError(DbException exception)
    {
        // 229 and 230: no permission on an object or a column. 262: no permission for a CREATE statement.
        // 297: no permission for the action. 3906: the database is read-only.
        return exception is SqlException { Number: 229 or 230 or 262 or 297 or 3906 };
    }

    public void Interrupt(DbConnection connection)
    {
        // Microsoft.Data.SqlClient sends an attention signal to the server when the CancellationToken of the command is
        // canceled, and the statement stops. No other step is necessary.
    }

    /// <summary>
    /// Creates a connection. <see cref="ConnectionProfile.DataSource"/> is a SqlClient connection string.
    /// </summary>
    /// <remarks>
    /// SQL Server has no read-only mode for a connection. A read-only connection uses the agent login of the
    /// <see cref="ICredentialStore"/> in place of the login of the profile, and <see cref="VerifyReadOnlyAsync"/> checks
    /// on the server that this login cannot write.
    /// </remarks>
    /// <exception cref="ReadOnlyAccessException"><paramref name="isReadOnly"/> is <see langword="true"/> and no agent login is saved.</exception>
    public DbConnection CreateConnection(ConnectionProfile profile, bool isReadOnly)
    {
        ArgumentNullException.ThrowIfNull(profile);

        SqlConnectionStringBuilder builder = new(profile.DataSource) { ApplicationName = "Glance" };
        if (isReadOnly)
        {
            AgentLogin login = credentials?.GetAgentLogin(profile)
                ?? throw new ReadOnlyAccessException($"No read-only login for agents is saved for {profile.Name}. Expose the database again in the Glance app.");
            // With Integrated Security, SqlClient would ignore the login and use the Windows account of the user.
            builder.IntegratedSecurity = false;
            builder.UserID = login.Login;
            builder.Password = login.Password;
            return new SqlConnection(builder.ConnectionString);
        }

        if (credentials?.GetPassword(profile) is { } password)
        {
            builder.Password = password;
        }

        return new SqlConnection(builder.ConnectionString);
    }

    public Task VerifyReadOnlyAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        return SqlServerPermissions.VerifyReadOnlyAsync(connection, cancellationToken);
    }

    public string QuoteIdentifier(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return SqlServerDdl.Quote(name);
    }

    public string FormatLiteral(object? value)
    {
        return value switch
        {
            null or DBNull => "NULL",
            bool flag => flag ? "1" : "0",
            double number => FormatFloat(number),
            float number => FormatFloat(number),
            long or int or short or byte or sbyte or ushort or uint or ulong or decimal =>
                Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
            byte[] bytes => $"0x{Convert.ToHexString(bytes)}",
            // A text with 7 decimal places does not convert to datetime, but a datetime2 value converts to every date and time type.
            DateTime dateTime => $"CAST('{dateTime.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture)}' AS datetime2)",
            DateTimeOffset dateTime => $"CAST('{dateTime.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture)}' AS datetimeoffset)",
            TimeSpan time => $"'{time.ToString("c", CultureInfo.InvariantCulture)}'",
            Guid guid => $"'{guid}'",
            IFormattable formattable => QuoteText(formattable.ToString(null, CultureInfo.InvariantCulture)),
            _ => QuoteText(value.ToString() ?? ""),
        };
    }

    public IReadOnlyList<string> SplitBatches(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);

        return SqlServerBatches.Split(sql);
    }

    public async Task<DatabaseSchema> GetSchemaAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        await using DbCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT s.name, o.name, RTRIM(o.type)
            FROM sys.objects AS o
            JOIN sys.schemas AS s ON s.schema_id = o.schema_id
            WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0
            ORDER BY s.name, o.name
            """;

        List<SchemaObject> objects = [];
        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            SchemaObjectKind kind = reader.GetString(2) == "V" ? SchemaObjectKind.View : SchemaObjectKind.Table;
            objects.Add(new SchemaObject(reader.GetString(1), kind, reader.GetString(0)));
        }

        return new DatabaseSchema(objects);
    }

    public async Task<ObjectDetails> GetObjectDetailsAsync(DbConnection connection, SchemaObject schemaObject, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(schemaObject);

        SqlServerCatalog catalog = await ReadCatalogAsync(connection, schemaObject, cancellationToken);
        return new ObjectDetails(
            [.. catalog.Columns.Select(c => new ColumnInfo(c.Name, SqlServerDdl.WriteType(c.Type, isForDdl: false), c.IsNullable, c.PrimaryKeyOrdinal))],
            [.. catalog.ForeignKeys.Select(f => new ForeignKeyInfo(f.Columns, $"{f.ReferencedSchema}.{f.ReferencedTable}", f.ReferencedColumns))],
            [.. catalog.Indexes.Select(i => new IndexInfo(i.Name, i.IsUnique, [.. i.Keys.Select(k => k.Column)]))],
            [.. catalog.Triggers.Select(t => t.Name)]);
    }

    public async Task<string> GetDdlAsync(DbConnection connection, SchemaObject schemaObject, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(schemaObject);

        return SqlServerDdl.Write(await ReadCatalogAsync(connection, schemaObject, cancellationToken));
    }

    private static Task<SqlServerCatalog> ReadCatalogAsync(DbConnection connection, SchemaObject schemaObject, CancellationToken cancellationToken)
    {
        return SqlServerCatalog.ReadAsync(connection, schemaObject.Schema ?? DefaultSchema, schemaObject.Name, cancellationToken);
    }

    private static string FormatFloat(double number)
    {
        // SQL Server cannot store infinity or NaN.
        if (!double.IsFinite(number))
        {
            return "NULL";
        }

        // "R" gives the shortest text that reads back as the same value. A number without "E" is a decimal literal in
        // T-SQL, so "E0" keeps it a float.
        string text = number.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('E', StringComparison.Ordinal) ? text : $"{text}E0";
    }

    // N keeps all Unicode characters in the literal.
    private static string QuoteText(string text)
    {
        return $"N'{text.Replace("'", "''", StringComparison.Ordinal)}'";
    }
}