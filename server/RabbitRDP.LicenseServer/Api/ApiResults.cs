namespace RabbitRDP.LicenseServer.Api;

internal static class ApiResults
{
    public static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public static IResult Error(string code, string message, int status) =>
        Results.Json(new { error = code, message }, statusCode: status);

    public static IResult Key(string key, long serverTime, string donationId, string edition) =>
        Results.Ok(new { key, serverTime, donationId, edition });

    public static bool IsValidEmail(string? email) =>
        !string.IsNullOrWhiteSpace(email) && email.Length <= 320 && email.Contains('@');

    public static bool IsValidEdition(string? edition) =>
        edition is "pro" or "vip";
}
