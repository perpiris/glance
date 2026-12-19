using System.Text.Json;
using System.Text.Json.Serialization;

using Glance.Core.Providers;

namespace Glance.Core.Settings;

/// <summary>
/// Reads and writes <c>connections.json</c> in <see cref="IAppPaths.DataFolder"/>: the recent connections, the colors and
/// the connections that agents can use.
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
        return (await ReadAsync(cancellationToken)).Recent;
    }

    /// <summary>
    /// Puts a connection first in the recent list. An entry with the same provider and data source is replaced.
    /// </summary>
    /// <returns>The new recent list, newest first.</returns>
    public async Task<IReadOnlyList<ConnectionProfile>> AddRecentAsync(ConnectionProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);

        ConnectionsFile file = await ReadAsync(cancellationToken);
        List<ConnectionProfile> updated =
        [
            profile,
            .. file.Recent.Where(p => p.ProviderId != profile.ProviderId || p.DataSource != profile.DataSource).Take(MaxRecent - 1),
        ];
        await WriteAsync(file with { Recent = updated }, cancellationToken);
        return updated;
    }

    /// <summary>
    /// Returns the color of a connection, or <see cref="ConnectionColor.None"/>.
    /// </summary>
    public async Task<ConnectionColor> GetColorAsync(ConnectionProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ConnectionsFile file = await ReadAsync(cancellationToken);
        return file.Colors.FirstOrDefault(c => c.IsFor(profile))?.Color ?? ConnectionColor.None;
    }

    /// <summary>
    /// Saves the color of a connection. <see cref="ConnectionColor.None"/> removes it.
    /// </summary>
    /// <remarks>The colors are not part of the recent list, so a connection keeps its color when it leaves that list.</remarks>
    public async Task SetColorAsync(ConnectionProfile profile, ConnectionColor color, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);

        ConnectionsFile file = await ReadAsync(cancellationToken);
        List<ConnectionColorEntry> colors = [.. file.Colors.Where(c => !c.IsFor(profile))];
        if (color != ConnectionColor.None)
        {
            colors.Add(new ConnectionColorEntry(profile.ProviderId, profile.DataSource, color));
        }

        await WriteAsync(file with { Colors = colors }, cancellationToken);
    }

    /// <summary>
    /// Returns the connections that agents can use through <c>glance-mcp.exe</c>. A new connection is not in this list.
    /// </summary>
    public async Task<IReadOnlyList<ConnectionProfile>> GetExposedAsync(CancellationToken cancellationToken)
    {
        return (await ReadAsync(cancellationToken)).Exposed;
    }

    /// <summary>
    /// Returns <see langword="true"/> if agents can use the connection.
    /// </summary>
    public async Task<bool> IsExposedAsync(ConnectionProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return (await ReadAsync(cancellationToken)).Exposed.Any(p => IsSameDatabase(p, profile));
    }

    /// <summary>
    /// Lets agents use a connection, or stops it.
    /// </summary>
    public async Task SetExposedAsync(ConnectionProfile profile, bool isExposed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);

        ConnectionsFile file = await ReadAsync(cancellationToken);
        List<ConnectionProfile> exposed = [.. file.Exposed.Where(p => !IsSameDatabase(p, profile))];
        if (isExposed)
        {
            exposed.Add(profile);
        }

        await WriteAsync(file with { Exposed = exposed }, cancellationToken);
    }

    /// <summary>
    /// Compares the data source without case, as Windows compares paths.
    /// </summary>
    internal static bool IsSameDatabase(ConnectionProfile a, ConnectionProfile b)
    {
        return a.ProviderId == b.ProviderId && string.Equals(a.DataSource, b.DataSource, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<ConnectionsFile> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path))
        {
            return ConnectionsFile.Empty;
        }

        try
        {
            await using FileStream stream = File.OpenRead(_path);
            ConnectionsFile? file = await JsonSerializer.DeserializeAsync(stream, ConnectionsJsonContext.Default.ConnectionsFile, cancellationToken);

            // A file from an older version has no "colors" or "exposed" list.
            return file is null
                ? ConnectionsFile.Empty
                : file with { Recent = file.Recent ?? [], Colors = file.Colors ?? [], Exposed = file.Exposed ?? [] };
        }
        catch (JsonException)
        {
            // A file that was changed by hand and is not valid. The next write replaces it.
            return ConnectionsFile.Empty;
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
internal sealed record ConnectionsFile(
    IReadOnlyList<ConnectionProfile> Recent, IReadOnlyList<ConnectionColorEntry> Colors, IReadOnlyList<ConnectionProfile> Exposed)
{
    public static ConnectionsFile Empty { get; } = new([], [], []);
}

/// <summary>
/// The color of 1 connection. The file compares the data source without case, as Windows compares paths.
/// </summary>
internal sealed record ConnectionColorEntry(string ProviderId, string DataSource, ConnectionColor Color)
{
    public bool IsFor(ConnectionProfile profile)
    {
        return ProviderId == profile.ProviderId && string.Equals(DataSource, profile.DataSource, StringComparison.OrdinalIgnoreCase);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(ConnectionsFile))]
internal sealed partial class ConnectionsJsonContext : JsonSerializerContext;