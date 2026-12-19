using System.Collections.ObjectModel;
using System.Data.Common;

using Glance.Core.Mvvm;
using Glance.Core.Providers;
using Glance.Core.Schema;

namespace Glance.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly IDatabaseProvider _provider;
    private readonly Func<Task<string?>> _pickDatabaseFile;

    /// <param name="provider">The provider that opens the database file.</param>
    /// <param name="pickDatabaseFile">Asks the user for a file. Returns <see langword="null"/> if the user cancels.</param>
    public MainViewModel(IDatabaseProvider provider, Func<Task<string?>> pickDatabaseFile)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(pickDatabaseFile);
        _provider = provider;
        _pickDatabaseFile = pickDatabaseFile;
        OpenCommand = new AsyncRelayCommand(OpenAsync);
    }

    public AsyncRelayCommand OpenCommand { get; }

    /// <summary>
    /// The tables and views of the open database.
    /// </summary>
    public ObservableCollection<SchemaObject> Objects { get; } = [];

    public string Status
    {
        get;
        private set => SetProperty(ref field, value);
    } = "Open a SQLite database file.";

    private async Task OpenAsync(CancellationToken cancellationToken)
    {
        string? path = await _pickDatabaseFile();
        if (path is null)
        {
            return;
        }

        ConnectionProfile profile = new(Path.GetFileName(path), _provider.Id, path);
        try
        {
            // To list the tables, no writes are necessary.
            await using DbConnection connection = _provider.CreateConnection(profile, isReadOnly: true);
            await connection.OpenAsync(cancellationToken);
            DatabaseSchema schema = await _provider.GetSchemaAsync(connection, cancellationToken);

            Objects.Clear();
            foreach (SchemaObject schemaObject in schema.Objects)
            {
                Objects.Add(schemaObject);
            }

            Status = $"{profile.Name}: {schema.Objects.Count} tables and views";
        }
        catch (DbException exception)
        {
            Objects.Clear();
            Status = $"Cannot open {profile.Name}: {exception.Message}";
        }
    }
}