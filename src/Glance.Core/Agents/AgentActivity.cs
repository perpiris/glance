namespace Glance.Core.Agents;

/// <summary>
/// Which audit entries the Agent Activity view shows. A <see langword="null"/> part matches all entries.
/// </summary>
public sealed record AuditFilter(string? AgentName, string? ConnectionName, AuditStatus? Status)
{
    public static AuditFilter All { get; } = new(null, null, null);

    public bool Matches(AuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return (AgentName is null || entry.Start.Caller.AgentName == AgentName)
            && (ConnectionName is null || entry.Start.ConnectionName == ConnectionName)
            && (Status is null || GetStatus(entry) == Status);
    }

    /// <summary>
    /// Returns the status of an entry. An entry without a result is <see cref="AuditStatus.Running"/>.
    /// </summary>
    public static AuditStatus GetStatus(AuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Outcome?.Status ?? AuditStatus.Running;
    }
}

/// <summary>
/// The calls of 1 agent session, newest first.
/// </summary>
/// <param name="SessionId">The id that <c>glance-mcp.exe</c> gives each session.</param>
/// <param name="AgentName">The agent of the session.</param>
/// <param name="Started">The time of the first call in the log.</param>
/// <param name="Entries">The calls that match the filter, newest first.</param>
public sealed record AgentSession(string SessionId, string AgentName, DateTimeOffset Started, IReadOnlyList<AuditEntry> Entries);

/// <summary>
/// Groups the audit entries by session for the Agent Activity view.
/// </summary>
public static class AgentActivity
{
    /// <summary>
    /// Returns the sessions that have entries that match the filter, the session with the newest call first.
    /// </summary>
    /// <param name="entries">The entries, newest first, as <see cref="AuditLog.GetRecentAsync"/> returns them.</param>
    /// <param name="filter">Which entries to keep.</param>
    public static IReadOnlyList<AgentSession> Group(IReadOnlyList<AuditEntry> entries, AuditFilter filter)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(filter);

        // GroupBy keeps the order of the first entry of each group, so the session with the newest call comes first.
        return
        [
            .. entries
                .GroupBy(e => e.Start.Caller.SessionId)
                .Select(session => new AgentSession(
                    session.Key,
                    session.First().Start.Caller.AgentName,
                    session.Min(e => e.Start.Timestamp),
                    [.. session.Where(filter.Matches)]))
                .Where(session => session.Entries.Count > 0),
        ];
    }
}