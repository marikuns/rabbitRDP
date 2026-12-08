namespace RabbitRDP.Updates.Tests;

public sealed class SemanticVersionTests
{
    [Theory]
    [InlineData("v0.26.0", "0.26.0")]
    [InlineData("0.26.0", "0.26.0")]
    [InlineData("V1.2.3", "1.2.3")]
    [InlineData("1.2", "1.2.0")]
    [InlineData("1", "1.0.0")]
    [InlineData("1.2.3+build.5", "1.2.3")]
    [InlineData("1.2.3-rc.1+sha", "1.2.3-rc.1")]
    public void ParsesValidVersions(string input, string expected)
    {
        Assert.True(SemanticVersion.TryParse(input, out var version));
        Assert.Equal(expected, version.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("v")]
    [InlineData("1.2.3.4")]
    [InlineData("a.b.c")]
    [InlineData("1.2.-3")]
    [InlineData("1.2.3-")]
    public void RejectsInvalidVersions(string input)
    {
        Assert.False(SemanticVersion.TryParse(input, out _));
    }

    [Theory]
    [InlineData("0.26.0", "0.27.0", -1)]
    [InlineData("0.27.0", "0.26.0", 1)]
    [InlineData("0.27.0", "0.27.0", 0)]
    [InlineData("0.27.0-beta.1", "0.27.0", -1)]
    [InlineData("0.27.0-beta.2", "0.27.0-beta.1", 1)]
    [InlineData("0.27.0-alpha", "0.27.0-beta", -1)]
    [InlineData("0.27.0-rc.1", "0.27.0-beta.11", 1)]
    public void ComparesVersions(string left, string right, int expectedSign)
    {
        var leftVersion = SemanticVersion.Parse(left);
        var rightVersion = SemanticVersion.Parse(right);
        Assert.Equal(expectedSign, Math.Sign(leftVersion.CompareTo(rightVersion)));
    }

    [Fact]
    public void ComparesPrereleaseIdentifiersPerSemVer()
    {
        var ordered = new[]
        {
            "1.0.0-alpha",
            "1.0.0-alpha.1",
            "1.0.0-alpha.beta",
            "1.0.0-beta",
            "1.0.0-beta.2",
            "1.0.0-beta.11",
            "1.0.0-rc.1",
            "1.0.0",
        };

        for (var i = 0; i < ordered.Length - 1; i++)
        {
            Assert.True(SemanticVersion.Parse(ordered[i]) < SemanticVersion.Parse(ordered[i + 1]));
        }
    }

    [Fact]
    public void BuildsFromAssemblyVersion()
    {
        var version = SemanticVersion.FromVersion(new Version(0, 26, 0, 0));
        Assert.Equal("0.26.0", version.ToString());
    }
}
