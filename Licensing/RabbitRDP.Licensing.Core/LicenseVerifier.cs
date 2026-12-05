using System.Security.Cryptography;
using System.Text.Json;

namespace RabbitRDP.Licensing;

public enum LicenseError
{
    None,
    Format,
    UnknownKid,
    Signature,
    Product,
    Version,
    Edition,
}

public sealed record LicenseVerification(
    bool Valid,
    LicensePayload? Payload,
    LicenseError Error,
    string Message);

/// <summary>Verifies the ECDSA signature and static claims of a Pro/VIP key offline.</summary>
public sealed class LicenseVerifier
{
    private readonly IReadOnlyDictionary<string, ECDsa> _keys;

    public LicenseVerifier(IReadOnlyDictionary<string, ECDsa>? keys = null)
    {
        _keys = keys ?? LicensePublicKeys.CreateDefault();
    }

    public LicenseVerification Verify(string? licenseText)
    {
        if (!LicenseKey.TrySplit(licenseText, out var payloadPart, out var signaturePart))
            return Fail(LicenseError.Format, "Неверный формат ключа.");

        byte[] payloadBytes;
        byte[] signature;
        LicensePayload? payload;
        try
        {
            payloadBytes = Base64Url.Decode(payloadPart);
            signature = Base64Url.Decode(signaturePart);
            payload = JsonSerializer.Deserialize<LicensePayload>(payloadBytes, LicenseJson.Options);
        }
        catch
        {
            return Fail(LicenseError.Format, "Ключ повреждён.");
        }

        if (payload is null)
            return Fail(LicenseError.Format, "Ключ повреждён.");

        if (!string.Equals(payload.Product, LicenseConstants.Product, StringComparison.Ordinal))
            return Fail(LicenseError.Product, "Ключ выпущен для другого продукта.");

        if (payload.V != LicenseConstants.FormatVersion)
            return Fail(LicenseError.Version, "Версия формата ключа не поддерживается.");

        if (!LicenseConstants.IsKnownEdition(payload.Edition))
            return Fail(LicenseError.Edition, "Неизвестная редакция ключа.");

        if (!_keys.TryGetValue(payload.Kid, out var key))
            return Fail(LicenseError.UnknownKid, "Ключ подписи неизвестен. Обновите приложение.");

        bool signatureOk;
        try
        {
            signatureOk = key.VerifyData(payloadBytes, signature, HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch
        {
            signatureOk = false;
        }

        if (!signatureOk)
            return Fail(LicenseError.Signature, "Подпись ключа недействительна.");

        return new LicenseVerification(true, payload, LicenseError.None, "");
    }

    private static LicenseVerification Fail(LicenseError error, string message,
        LicensePayload? payload = null) =>
        new(false, payload, error, message);
}
