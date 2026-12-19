namespace Glance.Core.Agents;

/// <summary>
/// The result of 1 agent call in the audit log.
/// </summary>
public enum AuditStatus
{
    /// <summary>
    /// The call started and has no result yet. A call that stays in this state stopped with a crash.
    /// </summary>
    Running,

    Success,

    Error,

    /// <summary>
    /// The query ran longer than <see cref="AgentLimits.Timeout"/>.
    /// </summary>
    Timeout,

    /// <summary>
    /// The read-only connection refused a write.
    /// </summary>
    Blocked,
}