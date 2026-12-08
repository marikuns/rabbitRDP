using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RabbitRDP.LicenseServer.Tests;

internal static class TestHelpers
{
    public static HttpClient Admin(LicenseServerFactory factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", LicenseServerFactory.AdminToken);
        return client;
    }

    public static async Task<(string Key, string DonationId)> IssueAsync(HttpClient admin,
        string edition = "pro", long? amountRub = null)
    {
        var (status, body) = await PostJsonAsync(admin, "/v1/admin/keys",
            new { email = "buyer@example.com", edition, amountRub });
        Assert.Equal(200, status);
        return (body.GetProperty("key").GetString()!, body.GetProperty("donationId").GetString()!);
    }

    public static Task<(int Status, JsonElement Body)> PostJsonAsync(HttpClient client,
        string path, object body) =>
        SendJsonAsync(client, HttpMethod.Post, path, body);

    public static async Task<(int Status, JsonElement Body)> SendJsonAsync(HttpClient client,
        HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
            request.Content = JsonContent.Create(body);

        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
        return ((int)response.StatusCode, document.RootElement.Clone());
    }

    public static string SignWebhook(string body) =>
        Sign(LicenseServerFactory.WebhookSecret, body);

    public static string Sign(string secret, string body)
    {
        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body));
        return Convert.ToHexString(mac).ToLowerInvariant();
    }

    /// <summary>Posts a Tribute webhook and returns the decoded response.</summary>
    public static async Task<(int Status, JsonElement Body)> SendTributeAsync(HttpClient client,
        object tributeEvent, string? signature = null, bool base64 = false)
    {
        var json = JsonSerializer.Serialize(tributeEvent, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/tribute")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

        if (signature is null)
        {
            signature = base64
                ? Convert.ToBase64String(HMACSHA256.HashData(
                    Encoding.UTF8.GetBytes(LicenseServerFactory.TributeApiKey),
                    Encoding.UTF8.GetBytes(json)))
                : Sign(LicenseServerFactory.TributeApiKey, json);
        }

        request.Headers.Add("trbt-signature", signature);

        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
        return ((int)response.StatusCode, document.RootElement.Clone());
    }

    /// <summary>Builds a valid Telegram Login payload, signed like the real widget.</summary>
    public static Dictionary<string, string> TelegramLogin(
        string botToken = LicenseServerFactory.TelegramBotToken,
        long userId = 777001,
        long? authDate = null,
        string username = "buyer")
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["id"] = userId.ToString(),
            ["auth_date"] = (authDate ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds()).ToString(),
            ["first_name"] = "Test",
            ["username"] = username,
        };
        fields["hash"] = SignTelegram(botToken, fields);
        return fields;
    }

    public static string SignTelegram(string botToken, IReadOnlyDictionary<string, string> fields)
    {
        var dataCheckString = string.Join("\n",
            fields.Where(pair => !string.Equals(pair.Key, "hash", StringComparison.Ordinal))
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key}={pair.Value}"));

        var secret = SHA256.HashData(Encoding.UTF8.GetBytes(botToken));
        var mac = HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(dataCheckString));
        return Convert.ToHexString(mac).ToLowerInvariant();
    }
}
