using System.Security.Cryptography;

namespace RabbitRDP.Licensing;

/// <summary>Public keys embedded into the client, addressed by the license "kid".</summary>
public static class LicensePublicKeys
{
    /// <summary>Base64 SubjectPublicKeyInfo (P-256) keyed by kid.</summary>
    public static IReadOnlyDictionary<string, string> Default { get; } = new Dictionary<string, string>
    {
        // Development key. Rotate (new kid + new public key) before the public release.
        ["k2026a"] = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE9KZLb7aG+MIwMm27dVEtK6LI/JRsIXz6+xXEFZJxfiIoVleknn2tl9vowvY2R2p5g9LuWkV18Zc4lNv0n7u0Nw==",
    };

    /// <summary>Parses all embedded keys into ECDsa instances.</summary>
    public static IReadOnlyDictionary<string, ECDsa> CreateDefault()
    {
        var result = new Dictionary<string, ECDsa>(StringComparer.Ordinal);
        foreach (var (kid, base64) in Default)
        {
            var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(base64), out _);
            result[kid] = key;
        }
        return result;
    }
}
