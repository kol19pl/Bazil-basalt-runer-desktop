using BasaltRunner.Services;
using Xunit;

namespace BasaltRunner.Tests;

public class VersionComparerTests
{
    [Theory]
    [InlineData("1.0.0", "1.0.1", -1)]
    [InlineData("1.0.1", "1.0.0", 1)]
    [InlineData("1.0.0", "1.0.0", 0)]
    [InlineData("v1.2.3", "1.2.3", 0)]          // prefiks "v" ignorowany
    [InlineData("V1.2.3", "1.2.4", -1)]
    [InlineData("1.2.3+abc123", "1.2.3", 0)]    // hash po "+" odrzucany
    [InlineData("1.2", "1.2.0", 0)]             // braki = 0
    [InlineData("2.0", "10.0", -1)]             // porównanie numeryczne, nie leksykograficzne
    [InlineData("1.0.0-rc1", "1.0.0", 0)]       // nienumeryczne fragmenty = 0
    [InlineData("", "0.0.0", 0)]
    [InlineData("1.0.10", "1.0.9", 1)]
    public void Compare_parses_versions(string a, string b, int expected)
    {
        Assert.Equal(expected, Math.Sign(VersionComparer.Compare(a, b)));
    }

    [Fact]
    public void CompareTag_treats_tag_like_version()
    {
        Assert.True(VersionComparer.CompareTag("v1.1.0", "1.0.9") > 0);
        Assert.True(VersionComparer.CompareTag("1.0.9", "1.0.9") == 0);
    }
}