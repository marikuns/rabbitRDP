using System.Security.Cryptography;
using System.Text;

namespace RabbitRDP.LicenseServer.Security;

public static class AdminAuth
{
    public static bool IsAuthorized(HttpContext context, string expectedToken)
    {
        if (string.IsNullOrEmpty(expectedToken))
            return false;

        var header = context.Request.Headers.Authorization.ToString();
        const string scheme = "Bearer ";
        if (!header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
            return false;

        var provided = header[scheme.Length..].Trim();
        var left = Encoding.UTF8.GetBytes(provided);
        var right = Encoding.UTF8.GetBytes(expectedToken);
        return left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right);
    }

    /// <summary>Verifies an HMAC-SHA256 webhook signature passed as hex (or base64 when allowed).</summary>
    public static bool IsWebhookSignatureValid(string secret, string body, string? signature,
        bool allowBase64 = false)
    {
        if (string.IsNullOrEmpty(secret) || string.IsNullOrWhiteSpace(signature))
            return false;

        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body));
        var provided = DecodeSignature(signature.Trim(), allowBase64);
        if (provided is null)
            return false;

        return provided.Length == expected.Length &&
               CryptographicOperations.FixedTimeEquals(provided, expected);
    }

    private static byte[]? DecodeSignature(string signature, bool allowBase64)
    {
        try
        {
            return Convert.FromHexString(signature);
        }
        catch (FormatException)
        {
            // Not hex; fall through to base64 when the caller allows it.
        }

        if (!allowBase64)
            return null;

        try
        {
            return Convert.FromBase64String(signature);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
