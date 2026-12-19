namespace Glance.Core.Providers;

/// <summary>
/// A saved connection. Contains no secrets.
/// </summary>
/// <param name="Name">The name that the user sees.</param>
/// <param name="ProviderId">The <see cref="IDatabaseProvider.Id"/> of the provider, for example "sqlite".</param>
/// <param name="DataSource">The database to connect to. For SQLite, the path of the database file.</param>
public sealed record ConnectionProfile(string Name, string ProviderId, string DataSource);