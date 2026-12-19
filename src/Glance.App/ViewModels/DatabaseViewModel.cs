using System.Data.Common;

using Glance.Core.Editor;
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

    // The folders of the tree (Tables, Views) with all their objects, also the objects that the filter hides.
    private List<(SchemaNodeViewModel Folder, List<SchemaNodeViewModel> Objects)> _folders = [];
    private IReadOnlyList<SchemaObject> _objects = [];
    private Task<SqlCompletion>? _completion;

    private DatabaseViewModel(IDatabaseProvider provider, ConnectionProfile profile, DbConnection connection)
    {
        _provider = provider;
        Profile = profile;
        Connection = connection;
        Node = new SchemaNodeViewModel(profile.Name, "", []) { Database = this, ToolTip = profile.DataSource, Icon = SchemaIcons.Database, IsExpanded = true };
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
    /// <see langword="true"/> if agents can read the database through <c>glance-mcp.exe</c>.
    /// </summary>
    public bool IsExposed
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>
    /// The text that the names of the shown tables and views contain. The compare ignores case. Empty shows all.
    /// </summary>
    public string Filter
    {
        get;
        set
        {
            field = value;
            ApplyFilter();
        }
    } = "";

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
        _objects = schema.Objects;
        // The names changed, so the autocomplete reads them again when it needs them.
        _completion = null;
        IReadOnlyList<SchemaNodeViewModel> folders = SchemaTreeBuilder.BuildRoots(
            schema, o => _provider.GetObjectDetailsAsync(Connection, o, CancellationToken.None));
        _folders = [.. folders.Select(f => (f, f.Children.ToList()))];
        Node.Children.Clear();
        foreach (SchemaNodeViewModel folder in folders)
        {
            Node.Children.Add(folder);
        }

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        foreach ((SchemaNodeViewModel folder, List<SchemaNodeViewModel> objects) in _folders)
        {
            List<SchemaNodeViewModel> shown = [.. objects.Where(o => o.Text.Contains(Filter, StringComparison.CurrentCultureIgnoreCase))];
            folder.Children.Clear();
            foreach (SchemaNodeViewModel node in shown)
            {
                folder.Children.Add(node);
            }

            folder.Detail = Filter.Length == 0 ? $"{objects.Count}" : $"{shown.Count} of {objects.Count}";
            if (Filter.Length > 0 && shown.Count > 0)
            {
                folder.IsExpanded = true;
            }
        }
    }

    /// <summary>
    /// Returns the autocomplete for this database. The first call reads the columns of all tables and views.
    /// </summary>
    public Task<SqlCompletion> GetCompletionAsync()
    {
        return _completion ??= ReadCompletionAsync();
    }

    private async Task<SqlCompletion> ReadCompletionAsync()
    {
        Dictionary<string, IReadOnlyList<ColumnInfo>> columns = new(StringComparer.OrdinalIgnoreCase);
        foreach (SchemaObject schemaObject in _objects)
        {
            try
            {
                columns[schemaObject.Name] = (await _provider.GetObjectDetailsAsync(Connection, schemaObject, CancellationToken.None)).Columns;
            }
            catch (DbException)
            {
                // An object that cannot be read, for example a view of a missing table, gets no column suggestions.
            }
        }

        return new SqlCompletion(_objects, columns);
    }

    public async ValueTask DisposeAsync()
    {
        await Connection.DisposeAsync();
    }
}