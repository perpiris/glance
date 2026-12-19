using Glance.Core.Providers;
using Glance.Core.Settings;

using Xunit;

namespace Glance.Core.Tests.Settings;

public sealed class ConnectionStoreTests : IAppPaths, IDisposable
{
    private readonly ConnectionStore _store;

    public ConnectionStoreTests()
    {
        // The folder does not exist yet: the store must create it.
        DataFolder = Path.Combine(Path.GetTempPath(), $"glance-tests-{Guid.NewGuid():N}");
        _store = new ConnectionStore(this);
    }

    public string DataFolder { get; }

    private string FilePath => Path.Combine(DataFolder, "connections.json");

    public void Dispose()
    {
        if (Directory.Exists(DataFolder))
        {
            Directory.Delete(DataFolder, recursive: true);
        }
    }

    [Fact]
    public async Task GetRecentAsyncIsEmptyWithoutAFile()
    {
        Assert.Empty(await _store.GetRecentAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AddRecentAsyncPutsTheNewestFirstAndReplacesTheSameFile()
    {
        await _store.AddRecentAsync(Sqlite("a.db"), TestContext.Current.CancellationToken);
        await _store.AddRecentAsync(Sqlite("b.db"), TestContext.Current.CancellationToken);
        await _store.AddRecentAsync(Sqlite("a.db"), TestContext.Current.CancellationToken);

        IReadOnlyList<ConnectionProfile> recent = await new ConnectionStore(this).GetRecentAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["a.db", "b.db"], recent.Select(p => p.Name));
    }

    [Fact]
    public async Task AddRecentAsyncKeepsOnlyTheNewestEntries()
    {
        for (int i = 0; i < ConnectionStore.MaxRecent + 2; i++)
        {
            await _store.AddRecentAsync(Sqlite($"{i}.db"), TestContext.Current.CancellationToken);
        }

        IReadOnlyList<ConnectionProfile> recent = await _store.GetRecentAsync(TestContext.Current.CancellationToken);

        Assert.Equal(ConnectionStore.MaxRecent, recent.Count);
        Assert.Equal("11.db", recent[0].Name);
        Assert.Equal("2.db", recent[^1].Name);
    }

    [Fact]
    public async Task AFileThatIsNotValidReadsAsEmptyAndTheNextAddReplacesIt()
    {
        Directory.CreateDirectory(DataFolder);
        await File.WriteAllTextAsync(FilePath, "{ not json", TestContext.Current.CancellationToken);

        Assert.Empty(await _store.GetRecentAsync(TestContext.Current.CancellationToken));

        await _store.AddRecentAsync(Sqlite("a.db"), TestContext.Current.CancellationToken);
        Assert.Single(await _store.GetRecentAsync(TestContext.Current.CancellationToken));
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public async Task TheFileIsReadableJson()
    {
        await _store.AddRecentAsync(Sqlite("a.db"), TestContext.Current.CancellationToken);

        string json = await File.ReadAllTextAsync(FilePath, TestContext.Current.CancellationToken);

        Assert.Contains("\"recent\"", json, StringComparison.Ordinal);
        Assert.Contains("\"providerId\": \"sqlite\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetColorAsyncSavesAndReplacesTheColorAndNoneRemovesIt()
    {
        ConnectionProfile profile = Sqlite("a.db");
        Assert.Equal(ConnectionColor.None, await _store.GetColorAsync(profile, TestContext.Current.CancellationToken));

        await _store.SetColorAsync(profile, ConnectionColor.Red, TestContext.Current.CancellationToken);
        await _store.SetColorAsync(profile, ConnectionColor.Green, TestContext.Current.CancellationToken);
        Assert.Equal(ConnectionColor.Green, await new ConnectionStore(this).GetColorAsync(profile, TestContext.Current.CancellationToken));

        await _store.SetColorAsync(profile, ConnectionColor.None, TestContext.Current.CancellationToken);
        Assert.Equal(ConnectionColor.None, await _store.GetColorAsync(profile, TestContext.Current.CancellationToken));
        Assert.DoesNotContain("Green", await File.ReadAllTextAsync(FilePath, TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheColorIgnoresTheCaseOfThePathAndStaysWhenTheRecentListChanges()
    {
        ConnectionProfile profile = Sqlite("a.db");
        await _store.SetColorAsync(profile, ConnectionColor.Red, TestContext.Current.CancellationToken);
        for (int i = 0; i < ConnectionStore.MaxRecent + 1; i++)
        {
            await _store.AddRecentAsync(Sqlite($"{i}.db"), TestContext.Current.CancellationToken);
        }

        ConnectionProfile upper = profile with { DataSource = profile.DataSource.ToUpperInvariant() };
        Assert.Equal(ConnectionColor.Red, await _store.GetColorAsync(upper, TestContext.Current.CancellationToken));
        Assert.Contains("\"color\": \"Red\"", await File.ReadAllTextAsync(FilePath, TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFileWithoutColorsStillReads()
    {
        Directory.CreateDirectory(DataFolder);
        await File.WriteAllTextAsync(FilePath, """{ "recent": [] }""", TestContext.Current.CancellationToken);

        Assert.Equal(ConnectionColor.None, await _store.GetColorAsync(Sqlite("a.db"), TestContext.Current.CancellationToken));
        await _store.AddRecentAsync(Sqlite("a.db"), TestContext.Current.CancellationToken);
        Assert.Single(await _store.GetRecentAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task NoConnectionIsExposedUntilTheUserExposesIt()
    {
        await _store.AddRecentAsync(Sqlite("a.db"), TestContext.Current.CancellationToken);

        Assert.Empty(await _store.GetExposedAsync(TestContext.Current.CancellationToken));
        Assert.False(await _store.IsExposedAsync(Sqlite("a.db"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SetExposedAsyncAddsAndRemovesAConnection()
    {
        await _store.SetExposedAsync(Sqlite("a.db"), isExposed: true, TestContext.Current.CancellationToken);
        await _store.SetExposedAsync(Sqlite("b.db"), isExposed: true, TestContext.Current.CancellationToken);
        await _store.SetExposedAsync(Sqlite("A.DB"), isExposed: true, TestContext.Current.CancellationToken);
        await _store.SetExposedAsync(Sqlite("b.db"), isExposed: false, TestContext.Current.CancellationToken);

        IReadOnlyList<ConnectionProfile> exposed = await _store.GetExposedAsync(TestContext.Current.CancellationToken);
        Assert.Equal(["A.DB"], exposed.Select(p => p.Name));
        Assert.True(await _store.IsExposedAsync(Sqlite("a.db"), TestContext.Current.CancellationToken));
        Assert.False(await _store.IsExposedAsync(Sqlite("b.db"), TestContext.Current.CancellationToken));
    }

    private ConnectionProfile Sqlite(string fileName)
    {
        return new ConnectionProfile(fileName, "sqlite", Path.Combine(DataFolder, fileName));
    }
}