using Glance.Providers.SqlServer;

using Xunit;

namespace Glance.Providers.Tests.SqlServer;

public class FormatLiteralTests
{
    private readonly SqlServerProvider _provider = new();

    [Fact]
    public void WritesNullForNullAndDbNull()
    {
        Assert.Equal("NULL", _provider.FormatLiteral(null));
        Assert.Equal("NULL", _provider.FormatLiteral(DBNull.Value));
    }

    [Fact]
    public void WritesTextAsAUnicodeLiteralWithDoubledQuotes()
    {
        Assert.Equal("N'it''s Καλημέρα'", _provider.FormatLiteral("it's Καλημέρα"));
    }

    [Fact]
    public void WritesNumbersInTheInvariantCulture()
    {
        Assert.Equal("1", _provider.FormatLiteral(true));
        Assert.Equal("-42", _provider.FormatLiteral(-42L));
        Assert.Equal("1234.5678", _provider.FormatLiteral(1234.5678m));
    }

    [Fact]
    public void WritesAFloatWithAnExponent()
    {
        Assert.Equal("2.5E0", _provider.FormatLiteral(2.5));
        Assert.Equal("1E+20", _provider.FormatLiteral(1e20));
        Assert.Equal("NULL", _provider.FormatLiteral(double.NaN));
    }

    [Fact]
    public void WritesBytesAsAHexLiteral()
    {
        Assert.Equal("0xCAFE", _provider.FormatLiteral(new byte[] { 0xCA, 0xFE }));
        Assert.Equal("0x", _provider.FormatLiteral(Array.Empty<byte>()));
    }

    [Fact]
    public void WritesDatesAndTimesThatConvertToEveryDateType()
    {
        Assert.Equal("CAST('2026-12-20T13:45:30.1234567' AS datetime2)", _provider.FormatLiteral(new DateTime(2026, 12, 20, 13, 45, 30).AddTicks(1234567)));
        Assert.Equal("CAST('2026-12-20T13:45:00' AS datetime2)", _provider.FormatLiteral(new DateTime(2026, 12, 20, 13, 45, 0)));
        Assert.Equal("CAST('2026-12-20T13:45:00+02:00' AS datetimeoffset)", _provider.FormatLiteral(new DateTimeOffset(2026, 12, 20, 13, 45, 0, TimeSpan.FromHours(2))));
        Assert.Equal("'13:45:30'", _provider.FormatLiteral(new TimeSpan(13, 45, 30)));
    }

    [Fact]
    public void WritesAGuidAsText()
    {
        Assert.Equal("'6f9619ff-8b86-d011-b42d-00c04fc964ff'", _provider.FormatLiteral(Guid.Parse("6F9619FF-8B86-D011-B42D-00C04FC964FF")));
    }

    [Theory]
    [InlineData("Orders", "[Orders]")]
    [InlineData("Odd Names", "[Odd Names]")]
    [InlineData("bracket]s", "[bracket]]s]")]
    public void QuoteIdentifierUsesBracketsAndDoublesTheClosingBracket(string name, string expected)
    {
        Assert.Equal(expected, _provider.QuoteIdentifier(name));
    }
}