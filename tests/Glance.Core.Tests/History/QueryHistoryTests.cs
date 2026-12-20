using Glance.Core.History;
using Glance.Core.Settings;

using Xunit;

namespace Glance.Core.Tests.History;

public sealed class QueryHistoryTests : IAppPaths, IDisposable
{
    private readonly QueryHistory _history;

    public QueryHistoryTests()
    {
        // The folder does not exist yet: the history must create it.
        DataFolder = Path.Combine(Path.GetTempPath(), $"glance-tests-{Guid.NewGuid():N}");
        _history = new QueryHistory(this);
    }

    public string DataFolder { get; }

    private string FilePath => Path.Combine(DataFolder, "history.jsonl");

    public void Dispose()
    {
        if (Directory.Exists(DataFolder))
        {
            Directory.Delete(DataFolder, recursive: true);
        }
    }

    [Fact]
    public async Task GetAllAsyncIsEmptyWithoutAFile()
    {
        Assert.Empty(await _history.GetAllAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReturnsTheEntriesNewestFirstWithAllValues()
    {
        HistoryEntry first = Entry("SELECT 1");
        HistoryEntry second = Entry("SELECT 'a\r\nb'") with { Error = "no such table: x" };
        await _history.AddAsync(first, TestContext.Current.CancellationToken);
        await _history.AddAsync(second, TestContext.Current.CancellationToken);

        Assert.Equal([second, first], await _history.GetAllAsync(TestContext.Current.CancellationToken));
        Assert.Equal(2, File.ReadAllLines(FilePath).Length);
    }

    [Fact]
    public async Task SkipsALineThatIsNotValidJson()
    {
        await _history.AddAsync(Entry("SELECT 1"), TestContext.Current.CancellationToken);
        await File.AppendAllTextAsync(FilePath, "not json\n", TestContext.Current.CancellationToken);

        Assert.Single(await _history.GetAllAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task KeepsOnlyTheNewestMaxEntries()
    {
        for (int i = 0; i < QueryHistory.MaxEntries + 3; i++)
        {
            await _history.AddAsync(Entry($"SELECT {i}"), TestContext.Current.CancellationToken);
        }

        IReadOnlyList<HistoryEntry> entries = await _history.GetAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(QueryHistory.MaxEntries, entries.Count);
        Assert.Equal($"SELECT {QueryHistory.MaxEntries + 2}", entries[0].Sql);
        Assert.Equal("SELECT 3", entries[^1].Sql);
        Assert.Equal(QueryHistory.MaxEntries, File.ReadAllLines(FilePath).Length);
    }

    [Fact]
    public async Task KeepsTheProviderAndTheConnectionName()
    {
        HistoryEntry entry = Entry("SELECT 1") with { ProviderId = "sqlserver", ConnectionName = "GlanceSample (localhost)" };
        await _history.AddAsync(entry, TestContext.Current.CancellationToken);

        Assert.Equal([entry], await _history.GetAllAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReadsALineOfAnOlderVersionWithoutTheProvider()
    {
        Directory.CreateDirectory(DataFolder);
        await File.WriteAllTextAsync(
            FilePath,
            """{"time":"2026-12-19T10:30:00+02:00","dataSource":"C:\\data\\chinook.db","sql":"SELECT 1","durationMilliseconds":12,"error":null}""",
            TestContext.Current.CancellationToken);

        HistoryEntry entry = Assert.Single(await _history.GetAllAsync(TestContext.Current.CancellationToken));

        Assert.Equal(Entry("SELECT 1"), entry);
    }

    private static HistoryEntry Entry(string sql)
    {
        return new HistoryEntry(new DateTimeOffset(2026, 12, 19, 10, 30, 0, TimeSpan.FromHours(2)), @"C:\data\chinook.db", sql, 12, null);
    }
}