namespace Glance.Core.Agents;

/// <summary>
/// The agent and the session that make a call. The MCP client gives the agent name.
/// </summary>
public sealed record AgentCaller(string AgentName, string SessionId);

/// <summary>
/// The part of an audit entry that the log writes before the call runs.
/// </summary>
/// <param name="Timestamp">The time when the call started.</param>
/// <param name="Caller">The agent and the session.</param>
/// <param name="Tool">The MCP tool, for example "run_query".</param>
/// <param name="ConnectionName">The connection that the agent asked for, or <see langword="null"/>.</param>
/// <param name="SqlText">The SQL text exactly as it runs, or <see langword="null"/>.</param>
/// <param name="Purpose">The reason that the agent gave, or <see langword="null"/>.</param>
public sealed record AuditStart(
    DateTimeOffset Timestamp, AgentCaller Caller, string Tool, string? ConnectionName, string? SqlText, string? Purpose);

/// <summary>
/// The part of an audit entry that the log writes after the call.
/// </summary>
/// <param name="Status">The result.</param>
/// <param name="Duration">The time from the start to the end of the call.</param>
/// <param name="RowsReturned">The number of rows that the agent got, or <see langword="null"/> if the call returns no rows.</param>
/// <param name="IsTruncated"><see langword="true"/> if the result had more rows than the limit.</param>
/// <param name="ErrorMessage">The error, or <see langword="null"/>.</param>
public sealed record AuditOutcome(AuditStatus Status, TimeSpan Duration, int? RowsReturned, bool IsTruncated, string? ErrorMessage);

/// <summary>
/// 1 row of the audit log.
/// </summary>
public sealed record AuditEntry(long Id, AuditStart Start, AuditOutcome? Outcome);