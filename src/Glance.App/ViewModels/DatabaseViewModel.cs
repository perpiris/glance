using System.Data.Common;

using Glance.Core.Mvvm;
using Glance.Core.Providers;
using Glance.Core.Schema;
using Glance.Core.Settings;

namespace Glance.App.ViewModels;

/// <summary>
/// 1 open database: its profile, the connection that reads its schema, and its root node in the schema tree.
/// The query tabs of the database have their own connections.
/// </summary>
public sealed class DatabaseViewModel : ObservableObject, IAsyncDisposable
{
    private readonly IDatabaseProvider _provider;

    private DatabaseViewModel(IDatabaseProvider provider, ConnectionProfile profile, DbConnection connection)
    {
        _provider = provider;
        Profile = profile;
        Connection = connection;
        Node = new SchemaNodeViewModel(profile.Name, "", []) { Database = this, ToolTip = profile.DataSource, IsExpanded = true };
    }

    public ConnectionProfile Profile { get; }

    /// <summary>
    /// The connection for the schema tree and the schema export.
    /// </summary>
    public DbConnection Connection { get; }

    /// <summary>
    /// The color of the database in the tree and in its tabs.
    /// </summary>
    public ConnectionColor Color
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>
    /// The root node of the database in the schema tree.
    /// </summary>
    public SchemaNodeViewModel Node { get; }

    /// <summary>
    /// Opens the database and reads its schema.
    /// </summary>
    /// <exception cref="DbException">The database cannot open.</exception>
    public static async Task<DatabaseViewModel> OpenAsync(IDatabaseProvider provider, ConnectionProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(profile);

        // The user has full read and write access. Only agents get read-only connections.
        DbConnection connection = provider.CreateConnection(profile, isReadOnly: false);
        try
        {
            await connection.OpenAsync(cancellationToken);
            DatabaseViewModel database = new(provider, profile, connection);
            await database.LoadSchemaAsync(cancellationToken);
            return database;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// <see langword="true"/> if this database is the file or server of <paramref name="profile"/>.
    /// </summary>
    public bool IsSame(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.ProviderId == Profile.ProviderId
            && string.Equals(Path.GetFullPath(profile.DataSource), Path.GetFullPath(Profile.DataSource), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Reads the schema again, for example after a <c>CREATE TABLE</c>. The tree collapses.
    /// </summary>
    public async Task LoadSchemaAsync(CancellationToken cancellationToken)
    {
        DatabaseSchema schema = await _provider.GetSchemaAsync(Connection, cancellationToken);
        Node.Children.Clear();
        foreach (SchemaNodeViewModel node in SchemaTreeBuilder.BuildRoots(
            schema, o => _provider.GetObjectDetailsAsync(Connection, o, CancellationToken.None)))
        {
            Node.Children.Add(node);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Connection.DisposeAsync();
    }
}