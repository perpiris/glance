namespace Glance.Core.Query;

/// <summary>
/// The error that stopped a run.
/// </summary>
/// <param name="BatchIndex">The 0-based index of the batch that failed.</param>
/// <param name="Message">The message of the database.</param>
public sealed record QueryError(int BatchIndex, string Message);