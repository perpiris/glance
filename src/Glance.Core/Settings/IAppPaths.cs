namespace Glance.Core.Settings;

/// <summary>
/// The folders that Glance uses on this computer. All OS paths go through this interface, see ADR 0000.
/// </summary>
public interface IAppPaths
{
    /// <summary>
    /// The folder for the files that the app and <c>glance-mcp.exe</c> share, for example <c>connections.json</c>.
    /// </summary>
    string DataFolder { get; }
}