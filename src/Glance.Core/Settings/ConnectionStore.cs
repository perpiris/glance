using System.Text.Json;
using System.Text.Json.Serialization;

using Glance.Core.Providers;

namespace Glance.Core.Settings;

/// <summary>
/// Reads and writes <c>connections.json</c> in <see cref="IAppPaths.DataFolder"/>.
/// </summary>
public sealed class ConnectionStore(IAppPaths paths)
{
    /// <summary>
    /// The number of recent connections that the file keeps.
    /// </summary>
    public const int MaxRecent = 10;

    private readonly string _path = Path.Combine(paths.DataFolder, "connections.json");

    /// <summary>
    /// Returns the recent connections, newest first. Returns an empty list if the file does not exist or is not valid.
    /// </summary>
    public async Task<IReadOnlyList<ConnectionProfile>> GetRecentAsync(CancellationToken cancellationToken)
    {
        ConnectionsFile? file = await ReadAsync(cancellationToken);
        return file?.Recent ?? [];
    }

    /// <summary>
    /// Puts a connection first in the recent list. An entry with the same provider and data source is replaced.
    /// </summary>
    /// <returns>The new recent list, newest first.</returns>
    public async Task<IReadOnlyList<ConnectionProfile>> AddRecentAsync(ConnectionProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);

        IReadOnlyList<ConnectionProfile> recent = await GetRecentAsync(cancellationToken);
        List<ConnectionProfile> updated =
        [
            profile,
            .. recent.Where(p => p.ProviderId != profile.ProviderId || p.DataSource != profile.DataSource).Take(MaxRecent - 1),
        ];
        await WriteAsync(new ConnectionsFile(updated), cancellationToken);
        return updated;
    }

    private async Task<ConnectionsFile?> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path))
        {
            return null;
        }

        try
        {
            await using FileStream stream = File.OpenRead(_path);
            return await JsonSerializer.DeserializeAsync(stream, ConnectionsJsonContext.Default.ConnectionsFile, cancellationToken);
        }
        catch (JsonException)
        {
            // A file that was changed by hand and is not valid. The next write replaces it.
            return null;
        }
    }

    private async Task WriteAsync(ConnectionsFile file, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

        // Write a temporary file and then replace the real file, so a reader never sees a file that is half written.
        string temporary = _path + ".tmp";
        await using (FileStream stream = File.Create(temporary))
        {
            await JsonSerializer.SerializeAsync(stream, file, ConnectionsJsonContext.Default.ConnectionsFile, cancellationToken);
        }

        File.Move(temporary, _path, overwrite: true);
    }
}

/// <summary>
/// The shape of <c>connections.json</c>.
/// </summary>
internal sealed record ConnectionsFile(IReadOnlyList<ConnectionProfile> Recent);

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ConnectionsFile))]
internal sealed partial class ConnectionsJsonContext : JsonSerializerContext;