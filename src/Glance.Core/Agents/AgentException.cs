namespace Glance.Core.Agents;

/// <summary>
/// A call that the agent made wrong, or that failed. The message goes to the agent and to the audit log.
/// </summary>
public sealed class AgentException : Exception
{
    public AgentException()
    {
    }

    public AgentException(string message)
        : base(message)
    {
    }

    public AgentException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public AgentException(AuditStatus status, string message)
        : base(message)
    {
        Status = status;
    }

    /// <summary>
    /// The status in the audit log: <see cref="AuditStatus.Error"/>, <see cref="AuditStatus.Timeout"/> or
    /// <see cref="AuditStatus.Blocked"/>.
    /// </summary>
    public AuditStatus Status { get; } = AuditStatus.Error;
}