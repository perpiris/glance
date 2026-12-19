namespace Glance.Core.Settings;

/// <summary>
/// The real folders: <c>%LocalAppData%\Glance</c> on Windows.
/// </summary>
/// <remarks>
/// This uses <see cref="Environment.GetFolderPath(Environment.SpecialFolder)"/> and not an API that needs a package identity,
/// so the unpackaged app and <c>glance-mcp.exe</c> get the same folder.
/// </remarks>
public sealed class AppPaths : IAppPaths
{
    public string DataFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Glance");
}