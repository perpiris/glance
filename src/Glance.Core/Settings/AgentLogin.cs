namespace Glance.Core.Settings;

/// <summary>
/// The login that agents use for a database that has no read-only connection mode, for example SQL Server. The
/// permissions of the login on the server make the agent connection read-only.
/// </summary>
/// <param name="Login">The name of the login.</param>
/// <param name="Password">The password of the login.</param>
public sealed record AgentLogin(string Login, string Password)
{
    /// <summary>
    /// The text has no password, so the login can go to a log or an error.
    /// </summary>
    public override string ToString()
    {
        return $"AgentLogin {{ Login = {Login} }}";
    }
}