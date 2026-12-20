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
    // The folders of the tree (Tables, Views). Each folder has groups of objects: 1 group for each schema, or else the
    // folder itself as the only group. The lists keep all objects, also the objects that the filter hides.
    private List<(SchemaNodeViewModel Folder, List<(SchemaNodeViewModel Group, List<SchemaNodeViewModel> Objects)> Groups)> _folders = [];
    private IReadOnlyList<SchemaObject> _objects = [];
    private Task<SqlCompletion>? _completion;

    private DatabaseViewModel(IDatabaseProvider provider, ConnectionProfile profile, DbConnection connection)
    {
        Provider = provider;
        Profile = profile;
        Connection = connection;
        Node = new SchemaNodeViewModel(profile.Name, "", []) { Database = this, ToolTip = profile.DataSource, Icon = SchemaIcons.Database, IsExpanded = true };
    }

    public ConnectionProfile Profile { get; }

    /// <summary>
    /// The provider of the database. The query tabs of the database use it too.
    /// </summary>
    public IDatabaseProvider Provider { get; }

    /// <summary>
    /// <see langword="true"/> if agents can get access to the database. Only SQLite has a read-only connection now:
    /// agent access to SQL Server needs a read-only login.
    /// </summary>
    public bool CanBeExposed => Profile.ProviderId == MainViewModel.FileProviderId;

    /// <summary>
    /// The number of tables and views.
    /// </summary>
    public int ObjectCount => _objects.Count;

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
        // A file can have 2 paths, for example a relative and a full path. A connection string is compared as text.
        return profile.ProviderId == Profile.ProviderId
            && (Profile.ProviderId == MainViewModel.FileProviderId
                ? string.Equals(Path.GetFullPath(profile.DataSource), Path.GetFullPath(Profile.DataSource), StringComparison.OrdinalIgnoreCase)
                : string.Equals(profile.DataSource, Profile.DataSource, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// <see langword="true"/> if the node is a table or view of this database.
    /// </summary>
    public bool Contains(SchemaNodeViewModel node)
    {
        return _folders.Any(f => f.Groups.Any(g => g.Objects.Contains(node)));
    }

    /// <summary>
    /// Reads the schema again, for example after a <c>CREATE TABLE</c>. The tree collapses.
    /// </summary>
    public async Task LoadSchemaAsync(CancellationToken cancellationToken)
    {
        DatabaseSchema schema = await Provider.GetSchemaAsync(Connection, cancellationToken);
        _objects = schema.Objects;
        // The names changed, so the autocomplete reads them again when it needs them.
        _completion = null;
        IReadOnlyList<SchemaNodeViewModel> folders = SchemaTreeBuilder.BuildRoots(
            schema, o => Provider.GetObjectDetailsAsync(Connection, o, CancellationToken.None));
        _folders = [.. folders.Select(f => (f, GroupsOf(f)))];
        Node.Children.Clear();
        foreach (SchemaNodeViewModel folder in folders)
        {
            Node.Children.Add(folder);
        }

        ApplyFilter();
    }

    // A folder whose children are schema nodes has a group for each schema. Else the folder is its own group.
    private static List<(SchemaNodeViewModel Group, List<SchemaNodeViewModel> Objects)> GroupsOf(SchemaNodeViewModel folder)
    {
        return folder.Children.Any(c => c.SchemaObject is null)
            ? [.. folder.Children.Select(g => (g, g.Children.ToList()))]
            : [(folder, folder.Children.ToList())];
    }

    private void ApplyFilter()
    {
        foreach ((SchemaNodeViewModel folder, List<(SchemaNodeViewModel Group, List<SchemaNodeViewModel> Objects)> groups) in _folders)
        {
            bool isGrouped = groups.Count != 1 || groups[0].Group != folder;
            if (isGrouped)
            {
                folder.Children.Clear();
            }

            int shownCount = 0;
            foreach ((SchemaNodeViewModel group, List<SchemaNodeViewModel> objects) in groups)
            {
                List<SchemaNodeViewModel> shown = [.. objects.Where(o => o.Text.Contains(Filter, StringComparison.CurrentCultureIgnoreCase))];
                Show(group, shown, objects.Count);
                shownCount += shown.Count;

                // A schema without a match does not show while the filter is on.
                if (isGrouped && (Filter.Length == 0 || shown.Count > 0))
                {
                    folder.Children.Add(group);
                }
            }

            int count = groups.Sum(g => g.Objects.Count);
            folder.Detail = Filter.Length == 0 ? $"{count}" : $"{shownCount} of {count}";
            if (Filter.Length > 0 && shownCount > 0)
            {
                folder.IsExpanded = true;
            }
        }
    }

    private void Show(SchemaNodeViewModel group, List<SchemaNodeViewModel> shown, int count)
    {
        group.Children.Clear();
        foreach (SchemaNodeViewModel node in shown)
        {
            group.Children.Add(node);
        }

        group.Detail = Filter.Length == 0 ? $"{count}" : $"{shown.Count} of {count}";
        if (Filter.Length > 0 && shown.Count > 0)
        {
            group.IsExpanded = true;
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
                columns[schemaObject.Name] = (await Provider.GetObjectDetailsAsync(Connection, schemaObject, CancellationToken.None)).Columns;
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