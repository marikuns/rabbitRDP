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

    public static string SignWebhook(string body)
    {
        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(LicenseServerFactory.WebhookSecret),
            Encoding.UTF8.GetBytes(body));
        return Convert.ToHexString(mac).ToLowerInvariant();
    }
}
