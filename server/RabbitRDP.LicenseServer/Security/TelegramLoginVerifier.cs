using System.Security.Cryptography;
using System.Text;

namespace RabbitRDP.LicenseServer.Security;

public sealed record TelegramLoginResult(bool Valid, long UserId, string? Username, string? Error)
{
    public static TelegramLoginResult Invalid(string error) => new(false, 0, null, error);
}

/// <summary>
/// Verifies Telegram Login Widget payloads locally:
/// HMAC-SHA256(data_check_string, SHA256(bot_token)) as hex.
/// </summary>
public static class TelegramLoginVerifier
{
    public const string InvalidSignature = "invalid_signature";
    public const string StaleAuth = "stale_auth";
    public const string NotConfigured = "telegram_not_configured";

    public static TelegramLoginResult Verify(string botToken,
        IReadOnlyDictionary<string, string> fields, long now, int maxAgeSeconds)
    {
        if (string.IsNullOrWhiteSpace(botToken))
            return TelegramLoginResult.Invalid(NotConfigured);

        if (!fields.TryGetValue("hash", out var hash) || string.IsNullOrWhiteSpace(hash))
            return TelegramLoginResult.Invalid(InvalidSignature);

        if (!fields.TryGetValue("id", out var rawId) || !long.TryParse(rawId, out var userId) ||
            userId <= 0)
        {
            return TelegramLoginResult.Invalid(InvalidSignature);
        }

        if (!fields.TryGetValue("auth_date", out var rawDate) || !long.TryParse(rawDate, out var authDate))
            return TelegramLoginResult.Invalid(InvalidSignature);

        // Allow a small clock skew for the future, but never for the past.
        if (authDate > now + 60 || now - authDate > maxAgeSeconds)
            return TelegramLoginResult.Invalid(StaleAuth);

        var dataCheckString = string.Join("\n",
            fields.Where(pair => !string.Equals(pair.Key, "hash", StringComparison.Ordinal))
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key}={pair.Value}"));

        var secret = SHA256.HashData(Encoding.UTF8.GetBytes(botToken));
        var expected = HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(dataCheckString));

        byte[]? provided;
        try
        {
            provided = Convert.FromHexString(hash.Trim());
        }
        catch (FormatException)
        {
            return TelegramLoginResult.Invalid(InvalidSignature);
        }

        if (provided.Length != expected.Length ||
            !CryptographicOperations.FixedTimeEquals(provided, expected))
        {
            return TelegramLoginResult.Invalid(InvalidSignature);
        }

        fields.TryGetValue("username", out var username);
        return new TelegramLoginResult(true, userId,
            string.IsNullOrWhiteSpace(username) ? null : username, null);
    }
}
