using System.Data.Common;

using Glance.Core.Providers;
using Glance.Providers.Sqlite;

using Xunit;

namespace Glance.Providers.Tests.Sqlite;

public class FormatLiteralTests
{
    private readonly SqliteProvider _provider = new();

    public static TheoryData<object?, string> Literals => new()
    {
        { null, "NULL" },
        { 7L, "7" },
        { 2.5, "2.5" },
        { 3.0, "3.0" },
        { true, "1" },
        { "it's", "'it''s'" },
        { new byte[] { 1, 255 }, "X'01FF'" },
    };

    // NULL is in Literals above. TheoryData does not take a null element.
    public static TheoryData<object> RoundTripValues =>
    [
        -9223372036854775808L,
        0.1,
        3.0,
        1e300,
        -2.5e-300,
        "it's\na \"test\"",
        "",
        new byte[] { 0, 1, 255 },
    ];

    [Theory]
    [MemberData(nameof(Literals))]
    public void FormatsTheValue(object? value, string expected)
    {
        Assert.Equal(expected, _provider.FormatLiteral(value));
    }

    [Theory]
    [MemberData(nameof(RoundTripValues))]
    public async Task SqliteReadsTheLiteralBackAsTheSameValueAndType(object value)
    {
        await using DbConnection connection = _provider.CreateConnection(new ConnectionProfile("Memory", "sqlite", ":memory:"), isReadOnly: false);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using DbCommand command = connection.CreateCommand();
        command.CommandText = $"SELECT {_provider.FormatLiteral(value)}";

        object? result = await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);

        Assert.Equal(value, result);
    }
}