using Glance.Core.Settings;

using Xunit;

namespace Glance.Core.Tests.Settings;

public sealed class SettingsStoreTests : IAppPaths, IDisposable
{
    private readonly SettingsStore _store;

    public SettingsStoreTests()
    {
        // The folder does not exist yet: the store must create it.
        DataFolder = Path.Combine(Path.GetTempPath(), $"glance-tests-{Guid.NewGuid():N}");
        _store = new SettingsStore(this);
    }

    public string DataFolder { get; }

    private string FilePath => Path.Combine(DataFolder, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(DataFolder))
        {
            Directory.Delete(DataFolder, recursive: true);
        }
    }

    [Fact]
    public async Task GetAsyncReturnsTheDefaultWithoutAFile()
    {
        Assert.Equal(AppSettings.Default, await _store.GetAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SaveAsyncKeepsTheSettingsForTheNextStart()
    {
        await _store.SaveAsync(new AppSettings(TreeWidth: 412), TestContext.Current.CancellationToken);

        AppSettings settings = await new SettingsStore(this).GetAsync(TestContext.Current.CancellationToken);

        Assert.Equal(412, settings.TreeWidth);
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public async Task AFileThatIsNotValidReadsAsTheDefault()
    {
        Directory.CreateDirectory(DataFolder);
        await File.WriteAllTextAsync(FilePath, "{ not json", TestContext.Current.CancellationToken);

        Assert.Equal(AppSettings.Default, await _store.GetAsync(TestContext.Current.CancellationToken));
    }
}