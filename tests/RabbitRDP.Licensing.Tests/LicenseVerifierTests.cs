using RabbitRDP.Licensing;
using Xunit;

namespace RabbitRDP.Licensing.Tests;

public sealed class LicenseVerifierTests
{
    private readonly TestLicenseAuthority _authority = new();

    private LicenseVerifier CreateVerifier() => new(_authority.PublicKeys);

    [Fact]
    public void Verifies_pro_key()
    {
        var key = _authority.Issue(LicenseConstants.EditionPro, lid: "0123456789abcdef");

        var result = CreateVerifier().Verify(key);

        Assert.True(result.Valid);
        Assert.Equal(LicenseConstants.EditionPro, result.Payload!.Edition);
        Assert.Equal("0123456789abcdef", result.Payload.Lid);
        Assert.DoesNotContain("hwid", key, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Verifies_vip_key_with_prefix_and_whitespace()
    {
        var key = _authority.Issue(LicenseConstants.EditionVip);
        var pasted = "  RBRDP-" + key + "\n";

        var result = CreateVerifier().Verify(pasted);

        Assert.True(result.Valid);
        Assert.True(result.Payload!.IsVip);
    }

    [Fact]
    public void Rejects_tampered_payload()
    {
        var key = _authority.Issue();
        var position = key.IndexOf('.') + 2;
        var replacement = key[position] == 'A' ? 'B' : 'A';
        var tampered = key[..position] + replacement + key[(position + 1)..];

        var result = CreateVerifier().Verify(tampered);

        Assert.False(result.Valid);
        Assert.Equal(LicenseError.Signature, result.Error);
    }

    [Fact]
    public void Rejects_wrong_product()
    {
        var key = _authority.Issue(product: "superrdp");

        var result = CreateVerifier().Verify(key);

        Assert.False(result.Valid);
        Assert.Equal(LicenseError.Product, result.Error);
    }

    [Fact]
    public void Rejects_unknown_kid()
    {
        var key = _authority.Issue(kid: "unknown");

        var result = CreateVerifier().Verify(key);

        Assert.False(result.Valid);
        Assert.Equal(LicenseError.UnknownKid, result.Error);
    }

    [Fact]
    public void Rejects_unknown_edition()
    {
        var key = _authority.Issue(edition: "personal");

        var result = CreateVerifier().Verify(key);

        Assert.False(result.Valid);
        Assert.Equal(LicenseError.Edition, result.Error);
    }

    [Fact]
    public void Rejects_unsupported_version()
    {
        var key = _authority.Issue(version: 99);

        var result = CreateVerifier().Verify(key);

        Assert.False(result.Valid);
        Assert.Equal(LicenseError.Version, result.Error);
    }

    [Fact]
    public void Rejects_empty_or_malformed_key()
    {
        Assert.Equal(LicenseError.Format, CreateVerifier().Verify("").Error);
        Assert.Equal(LicenseError.Format, CreateVerifier().Verify("no-dot").Error);
        Assert.Equal(LicenseError.Format, CreateVerifier().Verify("a.b.c").Error);
    }
}
