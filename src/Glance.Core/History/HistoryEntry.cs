namespace Glance.Core.History;

/// <summary>
/// 1 run of the user in the query history.
/// </summary>
/// <param name="Time">When the run started.</param>
/// <param name="DataSource">The database of the run, for example the path of a SQLite file. It has no password.</param>
/// <param name="Sql">The SQL text that ran.</param>
/// <param name="DurationMilliseconds">The time until the first page of the results was ready.</param>
/// <param name="Error">The error message, or <see langword="null"/> if the run did not fail.</param>
/// <param name="ProviderId">The provider of the database. <see langword="null"/> in entries from older versions, which are all SQLite.</param>
/// <param name="ConnectionName">The name of the connection. <see langword="null"/> in entries from older versions.</param>
public sealed record HistoryEntry(
    DateTimeOffset Time, string DataSource, string Sql, long DurationMilliseconds, string? Error, string? ProviderId = null, string? ConnectionName = null);