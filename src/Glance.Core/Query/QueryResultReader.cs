using System.Data.Common;

namespace Glance.Core.Query;

/// <summary>
/// Runs a SQL text and reads its first result set page by page.
/// </summary>
/// <remarks>
/// The reader stays open until <see cref="DisposeAsync"/>, so the rows are not all in memory at once.
/// While it is open, the database can keep a read lock. Other result sets of the SQL text are not read.
/// </remarks>
public sealed class QueryResultReader : IAsyncDisposable
{
    private readonly DbCommand _command;
    private readonly DbDataReader _reader;

    // The columns whose .NET type cannot load. The reader reads their bytes.
    private readonly bool[] _readAsBytes;

    private QueryResultReader(DbCommand command, DbDataReader reader, IReadOnlyList<ResultColumn> columns)
    {
        _command = command;
        _reader = reader;
        _readAsBytes = new bool[columns.Count];
        Columns = columns;
        IsComplete = columns.Count == 0;
    }

    /// <summary>
    /// The columns of the result set. Empty if the SQL text returns no rows, for example an <c>UPDATE</c>.
    /// </summary>
    public IReadOnlyList<ResultColumn> Columns { get; }

    /// <summary>
    /// <see langword="true"/> when all rows are read.
    /// </summary>
    public bool IsComplete { get; private set; }

    /// <summary>
    /// The number of rows that <c>INSERT</c>, <c>UPDATE</c> and <c>DELETE</c> statements changed, or -1 for a <c>SELECT</c>.
    /// </summary>
    public int RecordsAffected => _reader.RecordsAffected;

    public static Task<QueryResultReader> ExecuteAsync(DbConnection connection, string sql, CancellationToken cancellationToken)
    {
        return ExecuteAsync(connection, null, sql, cancellationToken);
    }

    /// <param name="connection">The open connection.</param>
    /// <param name="transaction">The open transaction of the connection, or <see langword="null"/> for none.</param>
    /// <param name="sql">The SQL text.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    public static async Task<QueryResultReader> ExecuteAsync(
        DbConnection connection, DbTransaction? transaction, string sql, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);

        DbCommand command = connection.CreateCommand();
        try
        {
            command.CommandText = sql;
            command.Transaction = transaction;
            DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            ResultColumn[] columns = new ResultColumn[reader.FieldCount];
            for (int i = 0; i < columns.Length; i++)
            {
                columns[i] = new ResultColumn(reader.GetName(i), reader.GetDataTypeName(i));
            }

            return new QueryResultReader(command, reader, columns);
        }
        catch
        {
            await command.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Reads up to <paramref name="maxRows"/> rows. Returns fewer rows at the end of the result set.
    /// A database <c>NULL</c> becomes <see langword="null"/>.
    /// A value of a CLR type that Glance cannot load, for example a SQL Server <c>hierarchyid</c>, becomes its bytes.
    /// A number that does not fit a .NET <see cref="decimal"/> becomes its text.
    /// </summary>
    public async Task<IReadOnlyList<object?[]>> ReadPageAsync(int maxRows, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRows);

        List<object?[]> rows = [];
        while (!IsComplete && rows.Count < maxRows)
        {
            if (!await _reader.ReadAsync(cancellationToken))
            {
                IsComplete = true;
                break;
            }

            object?[] row = new object?[Columns.Count];
            for (int i = 0; i < row.Length; i++)
            {
                row[i] = _reader.IsDBNull(i) ? null : ReadValue(i);
            }

            rows.Add(row);
        }

        return rows;
    }

    // SqlClient reads a SQL Server CLR type (hierarchyid, geography, geometry) as a type of Microsoft.SqlServer.Types.
    // Glance does not have that assembly, so the reader reads the bytes of the value, as SSMS shows them.
    private object ReadValue(int ordinal)
    {
        if (!_readAsBytes[ordinal])
        {
            try
            {
                return _reader.GetValue(ordinal);
            }
            catch (FileNotFoundException)
            {
                _readAsBytes[ordinal] = true;
            }
            catch (OverflowException)
            {
                // A SQL Server decimal can have 38 digits, and a .NET decimal only 28. The text keeps all digits.
                return _reader.GetProviderSpecificValue(ordinal).ToString() ?? "";
            }
        }

        byte[] bytes = new byte[_reader.GetBytes(ordinal, 0, null, 0, 0)];
        _reader.GetBytes(ordinal, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    public async ValueTask DisposeAsync()
    {
        await _reader.DisposeAsync();
        await _command.DisposeAsync();
    }
}