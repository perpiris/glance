using System.Collections.ObjectModel;

using Glance.Core.Agents;
using Glance.Core.Mvvm;

using Microsoft.Data.Sqlite;

namespace Glance.App.ViewModels;

/// <summary>
/// The Agent Activity view: the calls of the agents from <c>audit.db</c>, grouped by session, with filters.
/// </summary>
/// <remarks>The log opens read-only, so the user cannot change it from the app.</remarks>
public sealed class AgentActivityViewModel(AuditLog log) : ObservableObject
{
    /// <summary>
    /// The number of newest calls that the view reads.
    /// </summary>
    public const int MaxEntries = 1000;

    private static readonly FilterChoice AllAgents = new("All agents", null);
    private static readonly FilterChoice AllConnections = new("All databases", null);
    private static readonly FilterChoice AllStatuses = new("All results", null);

    private IReadOnlyList<AuditEntry> _entries = [];

    // Changes when a call starts or ends, so a refresh without changes keeps the list and its scroll position.
    private (int Count, long NewestId, int Completed) _version = (-1, 0, 0);

    public ObservableCollection<FilterChoice> Agents { get; } = [AllAgents];

    public ObservableCollection<FilterChoice> Connections { get; } = [AllConnections];

    public IReadOnlyList<FilterChoice> Statuses { get; } =
        [AllStatuses, .. Enum.GetValues<AuditStatus>().Select(s => new FilterChoice(s.ToString(), s))];

    public FilterChoice SelectedAgent
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? AllAgents))
            {
                ApplyFilter();
            }
        }
    } = AllAgents;

    public FilterChoice SelectedConnection
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? AllConnections))
            {
                ApplyFilter();
            }
        }
    } = AllConnections;

    public FilterChoice SelectedStatus
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? AllStatuses))
            {
                ApplyFilter();
            }
        }
    } = AllStatuses;

    /// <summary>
    /// The sessions with the calls that match the filters, the newest session first.
    /// </summary>
    public ObservableCollection<AgentSessionGroup> Sessions { get; } = [];

    /// <summary>
    /// For example "12 of 40 calls · 2 blocked · 1 failed", or the error if the log cannot be read.
    /// </summary>
    public string Summary
    {
        get;
        private set => SetProperty(ref field, value);
    } = "";

    /// <summary>
    /// Reads the log again. The list changes only if a call started or ended.
    /// </summary>
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<AuditEntry> entries;
        try
        {
            entries = await log.GetRecentAsync(MaxEntries, cancellationToken);
        }
        catch (Exception exception) when (exception is SqliteException or IOException or UnauthorizedAccessException)
        {
            Summary = $"Cannot read the audit log: {exception.Message}";
            return;
        }

        (int, long, int) version = (entries.Count, entries.Count > 0 ? entries[0].Id : 0, entries.Count(e => e.Outcome is not null));
        if (version == _version)
        {
            return;
        }

        _version = version;
        _entries = entries;
        AddChoices(Agents, entries.Select(e => e.Start.Caller.AgentName));
        AddChoices(Connections, entries.Select(e => e.Start.ConnectionName).OfType<string>());
        ApplyFilter();
    }

    /// <summary>
    /// Adds the new values to a filter box. The values stay sorted after the "All" choice, and the selection stays.
    /// </summary>
    private static void AddChoices(ObservableCollection<FilterChoice> choices, IEnumerable<string> values)
    {
        foreach (string value in values.Distinct().Order(StringComparer.OrdinalIgnoreCase))
        {
            if (choices.Any(c => (string?)c.Value == value))
            {
                continue;
            }

            int index = 1;
            while (index < choices.Count && string.Compare(choices[index].Text, value, StringComparison.OrdinalIgnoreCase) < 0)
            {
                index++;
            }

            choices.Insert(index, new FilterChoice(value, value));
        }
    }

    private void ApplyFilter()
    {
        AuditFilter filter = new((string?)SelectedAgent.Value, (string?)SelectedConnection.Value, (AuditStatus?)SelectedStatus.Value);
        IReadOnlyList<AgentSession> sessions = AgentActivity.Group(_entries, filter);
        Sessions.Clear();
        foreach (AgentSession session in sessions)
        {
            Sessions.Add(new AgentSessionGroup(session));
        }

        int shown = sessions.Sum(s => s.Entries.Count);
        int blocked = _entries.Count(e => AuditFilter.GetStatus(e) == AuditStatus.Blocked);
        int failed = _entries.Count(e => AuditFilter.GetStatus(e) is AuditStatus.Error or AuditStatus.Timeout);
        Summary = _entries.Count == 0
            ? "No agent has called Glance yet."
            : $"{shown} of {_entries.Count} calls · {blocked} blocked · {failed} failed";
    }
}