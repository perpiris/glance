using System.Data.Common;

namespace Glance.Core.Query;

/// <summary>
/// The error that stopped a run.
/// </summary>
/// <param name="BatchIndex">The 0-based index of the batch that failed.</param>
/// <param name="Exception">The error of the database. A provider can check it, for example for a lock.</param>
public sealed record QueryError(int BatchIndex, DbException Exception)
{
    /// <summary>
    /// The message of the database.
    /// </summary>
    public string Message => Exception.Message;
}