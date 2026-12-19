namespace Glance.Core.Agents;

/// <summary>
/// The limits of an agent query.
/// </summary>
/// <param name="MaxRows">The most rows that an agent gets from 1 query. The result tells the agent if there were more.</param>
/// <param name="Timeout">The longest time that a query can run.</param>
public sealed record AgentLimits(int MaxRows, TimeSpan Timeout)
{
    public static AgentLimits Default { get; } = new(MaxRows: 500, Timeout: TimeSpan.FromSeconds(30));
}