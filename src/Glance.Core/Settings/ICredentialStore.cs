using Glance.Core.Providers;

namespace Glance.Core.Settings;

/// <summary>
/// Keeps the passwords of connections outside <c>connections.json</c>. On Windows, the Windows Credential Manager keeps them.
/// </summary>
public interface ICredentialStore
{
    /// <summary>
    /// Returns the saved password of a connection, or <see langword="null"/> if none is saved.
    /// </summary>
    string? GetPassword(ConnectionProfile profile);

    /// <summary>
    /// Saves the password of a connection. A saved password is replaced.
    /// </summary>
    void SavePassword(ConnectionProfile profile, string password);

    /// <summary>
    /// Deletes the saved password of a connection. Does nothing if none is saved.
    /// </summary>
    void DeletePassword(ConnectionProfile profile);

    /// <summary>
    /// Returns the read-only login that agents use for a connection, or <see langword="null"/> if none is saved.
    /// </summary>
    AgentLogin? GetAgentLogin(ConnectionProfile profile);

    /// <summary>
    /// Saves the read-only login that agents use for a connection. A saved login is replaced.
    /// </summary>
    void SaveAgentLogin(ConnectionProfile profile, AgentLogin login);

    /// <summary>
    /// Deletes the agent login of a connection. Does nothing if none is saved.
    /// </summary>
    void DeleteAgentLogin(ConnectionProfile profile);
}