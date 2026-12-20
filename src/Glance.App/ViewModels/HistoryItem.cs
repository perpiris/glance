using System.Globalization;

using Glance.Core.History;

namespace Glance.App.ViewModels;

/// <summary>
/// 1 entry of the history list.
/// </summary>
public sealed class HistoryItem(HistoryEntry entry)
{
    public HistoryEntry Entry { get; } = entry;

    public string Sql => Entry.Sql.Trim();

    /// <summary>
    /// The database, the time, and the duration or the error.
    /// </summary>
    public string Detail => string.Join(
        " · ",
        Entry.ConnectionName ?? Path.GetFileName(Entry.DataSource),
        Entry.Time.LocalDateTime.ToString("g", CultureInfo.CurrentCulture),
        Entry.Error ?? $"{Entry.DurationMilliseconds:N0} ms");
}