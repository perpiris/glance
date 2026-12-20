using System.Globalization;

using Glance.Core.Agents;

namespace Glance.App.ViewModels;

/// <summary>
/// 1 agent call in the Agent Activity view.
/// </summary>
public sealed class AuditItemViewModel(AuditEntry entry)
{
    public AuditEntry Entry { get; } = entry;

    public AuditStatus Status { get; } = AuditFilter.GetStatus(entry);

    /// <summary>
    /// The local time of the call.
    /// </summary>
    public string Time => Entry.Start.Timestamp.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture);

    public string Tool => Entry.Start.Tool;

    public string Connection => Entry.Start.ConnectionName ?? "";

    public string Purpose => Entry.Start.Purpose ?? "";

    /// <summary>
    /// The SQL in 1 line, for the list. <see cref="FullSql"/> has the text as it ran.
    /// </summary>
    public string Sql => string.Join(' ', FullSql.Split(['\r', '\n', '\t', ' '], StringSplitOptions.RemoveEmptyEntries));

    public string FullSql => Entry.Start.SqlText ?? "";

    public string Error => Entry.Outcome?.ErrorMessage ?? "";

    public bool HasSql => FullSql.Length > 0;

    public bool HasError => Error.Length > 0;

    /// <summary>
    /// What the agent got, for example "12 rows", "500+ rows" if the limit cut the result, or "11 objects".
    /// </summary>
    public string Rows => Entry.Outcome?.RowsReturned is { } count
        ? $"{count}{(Entry.Outcome.IsTruncated ? "+" : "")} {Unit(count)}"
        : "";

    // The log keeps 1 count for each call. Only the query tools count rows.
    private string Unit(int count)
    {
        string unit = Tool switch
        {
            AgentGateway.ListConnectionsTool => "connection",
            AgentGateway.ListTablesTool or AgentGateway.GetSchemaTool => "object",
            _ => "row",
        };
        return count == 1 ? unit : unit + "s";
    }

    public string Duration => Entry.Outcome is { } outcome ? QueryTabViewModel.FormatDuration(outcome.Duration) : "";

    public string StatusText => Status.ToString();
}

/// <summary>
/// The calls of 1 session, for a group of the list.
/// </summary>
public sealed class AgentSessionGroup(AgentSession session) : List<AuditItemViewModel>(session.Entries.Select(e => new AuditItemViewModel(e)))
{
    /// <summary>
    /// The agent, the start time and the number of calls, for example "claude-code · started 09:12:04 · 8 calls".
    /// </summary>
    public string Header { get; } = string.Create(
        CultureInfo.CurrentCulture,
        $"{session.AgentName} · started {session.Started.ToLocalTime():HH:mm:ss} · {session.Entries.Count} {(session.Entries.Count == 1 ? "call" : "calls")}");
}

/// <summary>
/// 1 choice of a filter box. <see cref="Value"/> is <see langword="null"/> for the choice that shows all.
/// </summary>
public sealed record FilterChoice(string Text, object? Value)
{
    public override string ToString()
    {
        return Text;
    }
}