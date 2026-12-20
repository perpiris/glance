using System.Data.Common;

using Glance.Core.Providers;
using Glance.Core.Settings;
using Glance.Providers.SqlServer;

using Microsoft.Data.SqlClient;

using Xunit;

namespace Glance.Providers.Tests.SqlServer;

/// <summary>
/// The SQL Server for the tests: by default the container in samples/sqlserver with the GlanceSample database.
/// The environment variable GLANCE_SQLSERVER can give another connection string to a server with GlanceSample.
/// If the server is not available, the tests are skipped.
/// </summary>
internal static class SqlServerTestServer
{
    public static readonly string ConnectionString = Environment.GetEnvironmentVariable("GLANCE_SQLSERVER")
        ?? "Server=127.0.0.1,14330;Database=GlanceSample;User ID=sa;Password=Glance-Dev-2026!;TrustServerCertificate=True";

    public static readonly ConnectionProfile Sample = new("GlanceSample", "sqlserver", ConnectionString);

    /// <summary>
    /// The read-only login of GlanceSample, with db_datareader, VIEW DEFINITION and no UNMASK.
    /// </summary>
    public static readonly AgentLogin Agent = new("glance_agent", "Glance-Agent-2026!");

    private static readonly Lazy<Task<string?>> Unavailable = new(FindProblemAsync);

    /// <summary>
    /// Opens a connection to GlanceSample, or skips the test if the server is not available.
    /// </summary>
    public static async Task<DbConnection> OpenAsync(ConnectionProfile? profile = null, SqlServerProvider? provider = null)
    {
        string? problem = await Unavailable.Value;
        Assert.SkipWhen(problem is not null, $"No SQL Server with GlanceSample: {problem} See samples/sqlserver/README.md.");

        DbConnection connection = (provider ?? new SqlServerProvider()).CreateConnection(profile ?? Sample, isReadOnly: false);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        return connection;
    }

    /// <summary>
    /// Returns a connection string for the same server with another login or database.
    /// </summary>
    public static ConnectionProfile With(string? userId = null, string? password = null, string? database = null)
    {
        SqlConnectionStringBuilder builder = new(ConnectionString);
        builder.UserID = userId ?? builder.UserID;
        builder.Password = password ?? builder.Password;
        builder.InitialCatalog = database ?? builder.InitialCatalog;
        return Sample with { DataSource = builder.ConnectionString };
    }

    private static async Task<string?> FindProblemAsync()
    {
        SqlConnectionStringBuilder builder = new(ConnectionString) { ConnectTimeout = 3 };
        try
        {
            await using SqlConnection connection = new(builder.ConnectionString);
            await connection.OpenAsync();
            return null;
        }
        catch (SqlException exception)
        {
            return exception.Message;
        }
    }
}