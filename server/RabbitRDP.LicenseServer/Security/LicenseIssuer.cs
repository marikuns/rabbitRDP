using System.Security.Cryptography;
using RabbitRDP.Licensing;
using RabbitRDP.LicenseServer.Data;

namespace RabbitRDP.LicenseServer.Security;

/// <summary>Builds and signs Pro/VIP keys with the server's private ECDSA key.</summary>
public sealed class LicenseIssuer
{
    private readonly ECDsa _key;
    private readonly LicenseVerifier _verifier;

    public LicenseIssuer(ECDsa key, string kid)
    {
        _key = key ?? throw new ArgumentNullException(nameof(key));
        Kid = kid;
        _verifier = new LicenseVerifier(new Dictionary<string, ECDsa> { [kid] = key });
    }

    public string Kid { get; }

    /// <summary>Base64 SubjectPublicKeyInfo, for operator tooling.</summary>
    public string PublicKeyBase64 => Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo());

    public string Issue(DonationRecord donation, long now)
    {
        var payload = new LicensePayload
        {
            V = LicenseConstants.FormatVersion,
            Kid = Kid,
            Lid = donation.Id,
            Product = LicenseConstants.Product,
            Edition = donation.Edition,
            Iat = now,
            Features = FeaturesFor(donation.Edition),
            Jti = Guid.NewGuid().ToString("N"),
        };

        return LicenseKey.Format(LicenseSigner.Sign(payload, _key));
    }

    /// <summary>Verifies the signature only; used by diagnostics/tests.</summary>
    public LicensePayload? ReadVerified(string? licenseText) =>
        _verifier.Verify(licenseText).Payload;

    private static List<string> FeaturesFor(string edition) => edition == LicenseConstants.EditionVip
        ? new List<string>
        {
            LicenseConstants.FeatureBadge,
            LicenseConstants.FeatureTheme,
            LicenseConstants.FeatureFrame,
            LicenseConstants.FeatureEarlyAccess,
            LicenseConstants.FeaturePrioritySupport,
        }
        : new List<string>
        {
            LicenseConstants.FeatureBadge,
            LicenseConstants.FeatureTheme,
            LicenseConstants.FeatureFrame,
        };
}
