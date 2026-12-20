namespace Glance.App.ViewModels;

/// <summary>
/// What the user enters to connect to a SQL Server with a SQL login.
/// </summary>
/// <param name="Server">The server, for example <c>localhost</c> or <c>127.0.0.1,14330</c>.</param>
/// <param name="Database">The database, or empty for the default database of the login.</param>
/// <param name="Login">The SQL login.</param>
/// <param name="Password">The password. Glance saves it in the Windows Credential Manager, not in a file.</param>
/// <param name="TrustServerCertificate">If <see langword="true"/>, the connection accepts a certificate that Windows does not trust.</param>
public sealed record SqlServerLogin(string Server, string Database, string Login, string Password, bool TrustServerCertificate);