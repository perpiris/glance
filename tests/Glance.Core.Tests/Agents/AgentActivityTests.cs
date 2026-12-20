using Glance.Core.Agents;

using Xunit;

namespace Glance.Core.Tests.Agents;

public sealed class AgentActivityTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void GroupPutsTheSessionWithTheNewestCallFirst()
    {
        // Newest first, as the log returns them.
        AuditEntry[] entries =
        [
            Entry(4, "b", "codex", "chinook", AuditStatus.Success),
            Entry(3, "a", "claude-code", "chinook", AuditStatus.Blocked),
            Entry(2, "b", "codex", "sales", AuditStatus.Error),
            Entry(1, "a", "claude-code", "chinook", AuditStatus.Success),
        ];

        IReadOnlyList<AgentSession> sessions = AgentActivity.Group(entries, AuditFilter.All);

        Assert.Equal(["b", "a"], sessions.Select(s => s.SessionId));
        Assert.Equal([4L, 2L], sessions[0].Entries.Select(e => e.Id));
        Assert.Equal("claude-code", sessions[1].AgentName);
        Assert.Equal(Start.AddMinutes(1), sessions[1].Started);
    }

    [Fact]
    public void GroupKeepsOnlyTheEntriesThatMatchAndDropsEmptySessions()
    {
        AuditEntry[] entries =
        [
            Entry(3, "b", "codex", "chinook", AuditStatus.Success),
            Entry(2, "a", "claude-code", "chinook", AuditStatus.Blocked),
            Entry(1, "a", "claude-code", "sales", AuditStatus.Blocked),
        ];

        IReadOnlyList<AgentSession> sessions = AgentActivity.Group(entries, new AuditFilter(null, "chinook", AuditStatus.Blocked));

        AgentSession session = Assert.Single(sessions);
        Assert.Equal([2L], session.Entries.Select(e => e.Id));
    }

    [Fact]
    public void AnEntryWithoutAResultIsRunning()
    {
        AuditEntry running = new(1, new AuditStart(Start, new AgentCaller("claude-code", "a"), "run_query", "chinook", "SELECT 1", "test"), null);

        Assert.Equal(AuditStatus.Running, AuditFilter.GetStatus(running));
        Assert.True(new AuditFilter("claude-code", null, AuditStatus.Running).Matches(running));
        Assert.False(new AuditFilter("codex", null, null).Matches(running));
    }

    private static AuditEntry Entry(long id, string session, string agent, string connection, AuditStatus status)
    {
        return new AuditEntry(
            id,
            new AuditStart(Start.AddMinutes(id), new AgentCaller(agent, session), "run_query", connection, "SELECT 1", "test"),
            new AuditOutcome(status, TimeSpan.FromMilliseconds(5), null, false, null));
    }
}