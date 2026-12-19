using System.Text.Json;
using System.Text.Json.Serialization;

using Glance.Core.Settings;

namespace Glance.Core.History;

/// <summary>
/// Keeps the runs of the user in <c>history.jsonl</c> in the data folder, 1 JSON object on each line.
/// </summary>
/// <remarks>
/// A new run only adds a line to the end of the file. When the file has more than <see cref="MaxEntries"/> lines,
/// <see cref="GetAllAsync"/> writes it again with the newest entries only. A line that is not valid JSON is skipped.
/// </remarks>
// SemaphoreSlim needs Dispose only for its AvailableWaitHandle, which this class does not use.
#pragma warning disable CA1001
public sealed class QueryHistory
#pragma warning restore CA1001
{
    public const int MaxEntries = 1000;

    private readonly string _folder;
    private readonly string _path;

    // 2 tabs can save at the same time, and 2 appends to 1 file at the same time can fail.
    private readonly SemaphoreSlim _fileLock = new(1, 1);

    public QueryHistory(IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _folder = paths.DataFolder;
        _path = Path.Combine(_folder, "history.jsonl");
    }

    public async Task AddAsync(HistoryEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        string line = JsonSerializer.Serialize(entry, HistoryJsonContext.Default.HistoryEntry) + "\n";
        await _fileLock.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(_folder);
            await File.AppendAllTextAsync(_path, line, cancellationToken);
        }
        finally
        {
            _fileLock.Release();
        }
    }

    /// <summary>
    /// Returns the entries, newest first.
    /// </summary>
    public async Task<IReadOnlyList<HistoryEntry>> GetAllAsync(CancellationToken cancellationToken)
    {
        await _fileLock.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(_path))
            {
                return [];
            }

            string[] lines = await File.ReadAllLinesAsync(_path, cancellationToken);
            List<HistoryEntry> entries = [.. lines.Select(Parse).OfType<HistoryEntry>()];
            if (lines.Length > MaxEntries)
            {
                entries = entries[^Math.Min(MaxEntries, entries.Count)..];
                await WriteAllAsync(entries, cancellationToken);
            }

            entries.Reverse();
            return entries;
        }
        finally
        {
            _fileLock.Release();
        }
    }

    private static HistoryEntry? Parse(string line)
    {
        try
        {
            return JsonSerializer.Deserialize(line, HistoryJsonContext.Default.HistoryEntry);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task WriteAllAsync(List<HistoryEntry> entries, CancellationToken cancellationToken)
    {
        // Write a temporary file first, so a failure does not leave half a file.
        string temporaryPath = _path + ".tmp";
        await File.WriteAllLinesAsync(
            temporaryPath, entries.Select(e => JsonSerializer.Serialize(e, HistoryJsonContext.Default.HistoryEntry)), cancellationToken);
        File.Move(temporaryPath, _path, overwrite: true);
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(HistoryEntry))]
internal sealed partial class HistoryJsonContext : JsonSerializerContext;