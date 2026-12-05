using System.Security.Cryptography;
using RabbitRDP.Licensing;

namespace RabbitRDP.Licensing.Tests;

internal sealed class TestLicenseAuthority : IDisposable
{
    public const string Kid = "test";

    public ECDsa Key { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public IReadOnlyDictionary<string, ECDsa> PublicKeys { get; }

    public TestLicenseAuthority()
    {
        PublicKeys = new Dictionary<string, ECDsa> { [Kid] = Key };
    }

    public string Issue(string edition = LicenseConstants.EditionPro, long now = 0,
        string? lid = null, string? kid = null, string? product = null,
        int version = LicenseConstants.FormatVersion) =>
        LicenseSigner.Sign(new LicensePayload
        {
            V = version,
            Kid = kid ?? Kid,
            Lid = lid ?? Guid.NewGuid().ToString("N"),
            Product = product ?? LicenseConstants.Product,
            Edition = edition,
            Iat = now == 0 ? Now() : now,
            Features = new List<string> { LicenseConstants.FeatureBadge },
            Jti = Guid.NewGuid().ToString("N"),
        }, Key);

    public void Dispose() => Key.Dispose();

    public static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
}

internal static class TestFiles
{
    public static string NewDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "rabbitrdp-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
