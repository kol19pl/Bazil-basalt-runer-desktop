using BasaltRunner.Services;
using Xunit;

namespace BasaltRunner.Tests;

public class ContextParserTests
{
    [Theory]
    [InlineData("Kontekst 262K tokenów", 262 * 1024)]
    [InlineData("context 1.5K tokens", 1536)]              // przecinek dziesiętny
    [InlineData("2M context", 2 * 1024 * 1024)]
    [InlineData("Maks 1m tokenów", 1024 * 1024)]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("brak kontekstu", null)]
    [InlineData("8192 tokenów", null)]                     // bez jednostki K/M — regex nie pasuje
    public void Parse_extracts_token_limits(string? description, int? expected)
    {
        Assert.Equal(expected, ContextParser.Parse(description));
    }

    [Fact]
    public void Parse_rejects_values_overflowing_int()
    {
        // 999999999999K przekracza int.MaxValue → null zamiast przepełnienia
        Assert.Null(ContextParser.Parse("999999999999K"));
    }
}