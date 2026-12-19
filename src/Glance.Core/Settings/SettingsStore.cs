using System.Text.Json;
using System.Text.Json.Serialization;

namespace Glance.Core.Settings;

/// <summary>
/// The settings of the window that the app keeps between starts.
/// </summary>
/// <param name="TreeWidth">The width of the schema tree pane, in pixels.</param>
/// <param name="Theme">The theme of the app. A file from before the themes has none, so it gets System.</param>
public sealed record AppSettings(double TreeWidth, AppTheme Theme = AppTheme.System)
{
    public static AppSettings Default { get; } = new(TreeWidth: 320);
}

/// <summary>
/// The theme of the app. <see cref="System"/> follows the Windows setting.
/// </summary>
public enum AppTheme
{
    System,
    Light,
    Dark,
}

/// <summary>
/// Reads and writes <c>settings.json</c> in <see cref="IAppPaths.DataFolder"/>.
/// </summary>
public sealed class SettingsStore(IAppPaths paths)
{
    private readonly string _path = Path.Combine(paths.DataFolder, "settings.json");

    /// <summary>
    /// Returns the settings, or <see cref="AppSettings.Default"/> if the file does not exist or is not valid.
    /// </summary>
    public async Task<AppSettings> GetAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path))
        {
            return AppSettings.Default;
        }

        try
        {
            await using FileStream stream = File.OpenRead(_path);
            return await JsonSerializer.DeserializeAsync(stream, SettingsJsonContext.Default.AppSettings, cancellationToken) ?? AppSettings.Default;
        }
        catch (JsonException)
        {
            // A file that was changed by hand and is not valid. The next save replaces it.
            return AppSettings.Default;
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

        // Write a temporary file and then replace the real file, so a reader never sees a file that is half written.
        string temporary = _path + ".tmp";
        await using (FileStream stream = File.Create(temporary))
        {
            await JsonSerializer.SerializeAsync(stream, settings, SettingsJsonContext.Default.AppSettings, cancellationToken);
        }

        File.Move(temporary, _path, overwrite: true);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;