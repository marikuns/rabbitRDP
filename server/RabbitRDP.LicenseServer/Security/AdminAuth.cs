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

    /// <summary>Verifies an HMAC-SHA256 webhook signature passed as lowercase or uppercase hex.</summary>
    public static bool IsWebhookSignatureValid(string secret, string body, string? signature)
    {
        if (string.IsNullOrEmpty(secret) || string.IsNullOrWhiteSpace(signature))
            return false;

        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body));
        byte[] provided;
        try
        {
            provided = Convert.FromHexString(signature.Trim());
        }
        catch
        {
            return false;
        }

        return provided.Length == expected.Length &&
               CryptographicOperations.FixedTimeEquals(provided, expected);
    }
}
