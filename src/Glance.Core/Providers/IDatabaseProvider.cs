using System.Data.Common;

using Glance.Core.Schema;

namespace Glance.Core.Providers;

/// <summary>
/// The parts of database access that are different for each database engine.
/// Query execution with <see cref="DbCommand"/> and <see cref="DbDataReader"/> is shared and is not part of a provider.
/// </summary>
public interface IDatabaseProvider
{
    /// <summary>
    /// A short, stable identifier, for example "sqlite". <see cref="ConnectionProfile.ProviderId"/> refers to it.
    /// </summary>
    string Id { get; }

    /// <summary>
    /// Creates a connection that is not open yet.
    /// </summary>
    /// <param name="profile">The connection to create.</param>
    /// <param name="isReadOnly">
    /// If <see langword="true"/>, the database engine itself must refuse all writes.
    /// Do not rely on a check of the SQL text.
    /// </param>
    /// <exception cref="ReadOnlyAccessException">The provider cannot make a read-only connection for the profile.</exception>
    DbConnection CreateConnection(ConnectionProfile profile, bool isReadOnly);

    /// <summary>
    /// Checks an open read-only connection before an agent uses it. A provider whose connection mode refuses writes, for
    /// example SQLite, has nothing to check. A provider without such a mode checks the permissions of the login.
    /// </summary>
    /// <exception cref="ReadOnlyAccessException">The connection can write.</exception>
    Task VerifyReadOnlyAsync(DbConnection connection, CancellationToken cancellationToken);

    /// <summary>
    /// Splits a SQL text into parts that run one after another, each as its own command.
    /// SQLite: 1 statement for each part. SQL Server: 1 batch for each part, split on <c>GO</c> lines. A batch can hold many statements.
    /// Parts that contain only white space or only <c>;</c> are not returned.
    /// </summary>
    IReadOnlyList<string> SplitBatches(string sql);

    /// <summary>
    /// Quotes a table or column name, so that it is safe to put into SQL text.
    /// SQLite: <c>"name"</c>. SQL Server: <c>[name]</c>.
    /// </summary>
    string QuoteIdentifier(string name);

    /// <summary>
    /// Writes a value as a SQL literal, for example <c>NULL</c>, <c>2.5</c>, <c>'it''s'</c> or <c>X'0102'</c>.
    /// Numbers use the invariant culture, so the result does not depend on the settings of the user.
    /// </summary>
    string FormatLiteral(object? value);

    /// <summary>
    /// Returns <see langword="true"/> if the error says that another connection holds a lock that this connection waited for.
    /// </summary>
    bool IsLockError(DbException exception);

    /// <summary>
    /// Returns <see langword="true"/> if the error says that a read-only connection refused a write.
    /// </summary>
    bool IsReadOnlyError(DbException exception);

    /// <summary>
    /// Stops the statement that runs on the connection. Another thread can call it. The statement fails with an error.
    /// </summary>
    /// <remarks>Some drivers, for example Microsoft.Data.Sqlite, do not stop a running statement on a cancel.</remarks>
    void Interrupt(DbConnection connection);

    /// <summary>
    /// Reads the tables and views of an open connection.
    /// </summary>
    Task<DatabaseSchema> GetSchemaAsync(DbConnection connection, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the columns, foreign keys, indexes and triggers of 1 table or view.
    /// </summary>
    Task<ObjectDetails> GetObjectDetailsAsync(DbConnection connection, SchemaObject schemaObject, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the SQL that creates a table or view, then its indexes and triggers. Each statement ends with <c>;</c>.
    /// SQL Server: a <c>GO</c> line follows each statement, because <c>CREATE VIEW</c> and <c>CREATE TRIGGER</c> must start a batch.
    /// The DDL of a SQL Server history table is only a comment, because the DDL of its system-versioned table creates it.
    /// </summary>
    Task<string> GetDdlAsync(DbConnection connection, SchemaObject schemaObject, CancellationToken cancellationToken);
}