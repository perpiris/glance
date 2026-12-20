using System.Data.Common;

using Glance.Core.Providers;

namespace Glance.Providers.SqlServer;

/// <summary>
/// Finds the permissions of the current login that can change data or the schema. SQL Server has no read-only mode for
/// a connection, so only the permissions of the login make an agent connection read-only.
/// </summary>
internal static class SqlServerPermissions
{
    // The effective permissions on the server, the database, each schema and each user object, also the permissions
    // from roles and from public. Only a permission in the list of read permissions is permitted. A permission that SQL
    // Server adds in a later version is refused until it is in the list.
    //
    // 2 results are not a risk and are skipped:
    // - The schema of a fixed database role, for example db_datareader. The role owns it, so each member gets CONTROL on
    //   it. It is skipped only while it has no objects.
    // - A temporal history table. SQL Server reports INSERT on it for each login that can read its temporal table, but
    //   the engine refuses changes to it (error 13559), and only a login with ALTER can stop the versioning.
    private const string FindWritePermissions = """
        SELECT TOP (5) p.scope + CASE WHEN p.entity = N'' THEN N'' ELSE N' ' + p.entity END, p.permission_name
        FROM (
            SELECT N'server' AS scope, N'' AS entity, permission_name FROM sys.fn_my_permissions(NULL, N'SERVER')
            UNION ALL
            SELECT N'database', QUOTENAME(DB_NAME()), permission_name FROM sys.fn_my_permissions(NULL, N'DATABASE')
            UNION ALL
            SELECT N'schema', QUOTENAME(s.name), p.permission_name
            FROM sys.schemas AS s
            CROSS APPLY sys.fn_my_permissions(QUOTENAME(s.name), N'SCHEMA') AS p
            WHERE NOT (s.schema_id BETWEEN 16384 AND 16399 AND NOT EXISTS (SELECT 1 FROM sys.objects AS o WHERE o.schema_id = s.schema_id))
            UNION ALL
            SELECT N'object', QUOTENAME(SCHEMA_NAME(o.schema_id)) + N'.' + QUOTENAME(o.name), p.permission_name
            FROM sys.objects AS o
            CROSS APPLY sys.fn_my_permissions(QUOTENAME(SCHEMA_NAME(o.schema_id)) + N'.' + QUOTENAME(o.name), N'OBJECT') AS p
            WHERE o.is_ms_shipped = 0 AND o.parent_object_id = 0
                AND NOT EXISTS (SELECT 1 FROM sys.tables AS t WHERE t.object_id = o.object_id AND t.temporal_type = 1)
        ) AS p
        WHERE p.permission_name NOT LIKE N'VIEW %'
            AND p.permission_name NOT IN (
                N'CONNECT', N'CONNECT SQL', N'CONNECT ANY DATABASE', N'SELECT', N'SELECT ALL USER SECURABLES',
                N'REFERENCES', N'SHOWPLAN', N'UNMASK')
        ORDER BY p.scope, p.entity, p.permission_name;
        """;

    /// <summary>
    /// Throws if the login of the open connection can write.
    /// </summary>
    /// <exception cref="ReadOnlyAccessException">The login has a permission that is not a read permission.</exception>
    public static async Task VerifyReadOnlyAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        await using DbCommand command = connection.CreateCommand();
        command.CommandText = FindWritePermissions;
        List<string> found = [];
        await using (DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                found.Add($"{reader.GetString(1)} on {reader.GetString(0)}");
            }
        }

        if (found.Count > 0)
        {
            throw new ReadOnlyAccessException(
                $"The agent login can change data, so Glance does not use it. It has {string.Join(", ", found)}. "
                + "Use a login with only read permissions, for example a member of db_datareader.");
        }
    }
}