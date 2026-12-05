using System.Text;
using System.Text.Json;
using Xunit;

namespace RabbitRDP.LicenseServer.Tests;

public sealed class PaymentWebhookTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Creates_a_key_for_a_signed_payment()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var (status, body) = await SendAsync(client, new
        {
            paymentId = "pay-1",
            email = "buyer@example.com",
            edition = "pro",
            amountRub = 700,
        });

        Assert.Equal(200, status);
        Assert.Equal("created", body.GetProperty("status").GetString());
        Assert.Equal("pro", body.GetProperty("edition").GetString());
        Assert.Equal(700, body.GetProperty("amountRub").GetInt64());
        Assert.True(factory.CreateVerifier().Verify(body.GetProperty("key").GetString()).Valid);
    }

    [Fact]
    public async Task Repeated_payment_is_idempotent()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();
        var payload = new
        {
            paymentId = "pay-2",
            email = "buyer@example.com",
            edition = "vip",
        };

        var (firstStatus, first) = await SendAsync(client, payload);
        var (secondStatus, second) = await SendAsync(client, payload);

        Assert.Equal(200, firstStatus);
        Assert.Equal(200, secondStatus);
        Assert.Equal("created", first.GetProperty("status").GetString());
        Assert.Equal("already_processed", second.GetProperty("status").GetString());
        Assert.Equal(first.GetProperty("donationId").GetString(),
            second.GetProperty("donationId").GetString());
        Assert.Equal(1, factory.Repository.Count(null, null));
    }

    [Fact]
    public async Task Rejects_bad_signature()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var (status, body) = await SendAsync(client, new
        {
            paymentId = "pay-3",
            email = "buyer@example.com",
            edition = "pro",
        }, signature: "deadbeef");

        Assert.Equal(401, status);
        Assert.Equal("invalid_signature", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Rejects_unknown_edition()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var (status, body) = await SendAsync(client, new
        {
            paymentId = "pay-4",
            email = "buyer@example.com",
            edition = "business",
        });

        Assert.Equal(400, status);
        Assert.Equal("bad_edition", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Rejects_missing_email()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var (status, body) = await SendAsync(client, new
        {
            paymentId = "pay-5",
            edition = "pro",
        });

        Assert.Equal(400, status);
        Assert.Equal("bad_request", body.GetProperty("error").GetString());
    }

    private static async Task<(int Status, JsonElement Body)> SendAsync(HttpClient client,
        object payload, string? signature = null)
    {
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/payments/test")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Signature", signature ?? TestHelpers.SignWebhook(json));

        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
        return ((int)response.StatusCode, document.RootElement.Clone());
    }
}
