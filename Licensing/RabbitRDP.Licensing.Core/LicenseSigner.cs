using System.Security.Cryptography;
using System.Text.Json;

namespace RabbitRDP.Licensing;

/// <summary>Creates compact signed licenses: base64url(payload) + "." + base64url(signature).</summary>
public static class LicenseSigner
{
    public static string Sign(LicensePayload payload, ECDsa key)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(key);

        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload, LicenseJson.Options);
        var signature = key.SignData(payloadBytes, HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return Base64Url.Encode(payloadBytes) + "." + Base64Url.Encode(signature);
    }
}
