using RabbitRDP.Licensing;
using Xunit;

namespace RabbitRDP.Licensing.Tests;

public sealed class LicenseKeyTests
{
    [Theory]
    [InlineData("  RBRDP-abc.def  ", "abc.def")]
    [InlineData("rbrdp-abc.def", "abc.def")]
    [InlineData("abc.def", "abc.def")]
    [InlineData("abc . def", "abc.def")]
    public void Normalize_strips_prefix_and_whitespace(string input, string expected)
    {
        Assert.Equal(expected, LicenseKey.Normalize(input));
    }

    [Fact]
    public void TrySplit_accepts_one_dot()
    {
        Assert.True(LicenseKey.TrySplit("RBRDP-payload.signature", out var payload, out var signature));
        Assert.Equal("payload", payload);
        Assert.Equal("signature", signature);
    }

    [Theory]
    [InlineData("")]
    [InlineData("payload")]
    [InlineData(".signature")]
    [InlineData("payload.")]
    [InlineData("a.b.c")]
    public void TrySplit_rejects_malformed_tokens(string input)
    {
        Assert.False(LicenseKey.TrySplit(input, out _, out _));
    }

    [Fact]
    public void Format_adds_product_prefix()
    {
        Assert.Equal("RBRDP-abc.def", LicenseKey.Format("abc.def"));
    }
}
