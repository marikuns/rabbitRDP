using RabbitRDP.LicenseServer.Security;
using Xunit;

namespace RabbitRDP.LicenseServer.Tests;

public sealed class TelegramLoginTests
{
    private const string BotToken = LicenseServerFactory.TelegramBotToken;

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    [Fact]
    public void Accepts_a_correctly_signed_payload()
    {
        var fields = TestHelpers.TelegramLogin(userId: 42);

        var result = TelegramLoginVerifier.Verify(BotToken, fields, Now, 3600);

        Assert.True(result.Valid);
        Assert.Equal(42, result.UserId);
        Assert.Equal("buyer", result.Username);
    }

    [Fact]
    public void Rejects_a_tampered_field()
    {
        var fields = TestHelpers.TelegramLogin();
        fields["username"] = "attacker";

        var result = TelegramLoginVerifier.Verify(BotToken, fields, Now, 3600);

        Assert.False(result.Valid);
        Assert.Equal(TelegramLoginVerifier.InvalidSignature, result.Error);
    }

    [Fact]
    public void Rejects_a_tampered_hash()
    {
        var fields = TestHelpers.TelegramLogin();
        fields["hash"] = new string('a', fields["hash"].Length);

        var result = TelegramLoginVerifier.Verify(BotToken, fields, Now, 3600);

        Assert.False(result.Valid);
    }

    [Fact]
    public void Rejects_stale_auth_data()
    {
        var fields = TestHelpers.TelegramLogin(authDate: Now - 7200);

        var result = TelegramLoginVerifier.Verify(BotToken, fields, Now, 3600);

        Assert.False(result.Valid);
        Assert.Equal(TelegramLoginVerifier.StaleAuth, result.Error);
    }

    [Fact]
    public void Rejects_missing_user_id()
    {
        var fields = TestHelpers.TelegramLogin();
        fields.Remove("id");

        var result = TelegramLoginVerifier.Verify(BotToken, fields, Now, 3600);

        Assert.False(result.Valid);
    }

    [Fact]
    public void Reports_a_missing_bot_token()
    {
        var fields = TestHelpers.TelegramLogin();

        var result = TelegramLoginVerifier.Verify("", fields, Now, 3600);

        Assert.False(result.Valid);
        Assert.Equal(TelegramLoginVerifier.NotConfigured, result.Error);
    }

    [Fact]
    public async Task Public_endpoint_returns_only_the_buyers_keys()
    {
        using var factory = new LicenseServerFactory(telegramBotToken: BotToken,
            telegramBotUsername: LicenseServerFactory.TelegramBotUsername);
        using var admin = TestHelpers.Admin(factory);
        using var client = factory.CreateClient();

        await IssueForTelegramAsync(client, purchaseId: 2001, telegramUserId: 42);
        await IssueForTelegramAsync(client, purchaseId: 2002, telegramUserId: 42);
        await IssueForTelegramAsync(client, purchaseId: 2003, telegramUserId: 43);

        var (status, body) = await TestHelpers.PostJsonAsync(client, "/v1/public/telegram/keys",
            TestHelpers.TelegramLogin(userId: 42));

        Assert.Equal(200, status);
        Assert.Equal(42, body.GetProperty("user").GetProperty("id").GetInt64());
        var keys = body.GetProperty("keys");
        Assert.Equal(2, keys.GetArrayLength());
        Assert.All(keys.EnumerateArray(), item =>
            Assert.StartsWith("RBRDP-", item.GetProperty("key").GetString()));
    }

    [Fact]
    public async Task Public_endpoint_rejects_a_tampered_payload()
    {
        using var factory = new LicenseServerFactory(telegramBotToken: BotToken,
            telegramBotUsername: LicenseServerFactory.TelegramBotUsername);
        using var client = factory.CreateClient();
        await IssueForTelegramAsync(client, purchaseId: 2001, telegramUserId: 42);

        var payload = TestHelpers.TelegramLogin(userId: 42);
        payload["id"] = "43";

        var (status, body) = await TestHelpers.PostJsonAsync(client, "/v1/public/telegram/keys",
            payload);

        Assert.Equal(401, status);
        Assert.Equal("invalid_signature", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Public_endpoint_reports_missing_bot_configuration()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var (status, body) = await TestHelpers.PostJsonAsync(client, "/v1/public/telegram/keys",
            TestHelpers.TelegramLogin());

        Assert.Equal(503, status);
        Assert.Equal("telegram_not_configured", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Config_endpoint_exposes_the_bot_username_only()
    {
        using var factory = new LicenseServerFactory(telegramBotToken: BotToken,
            telegramBotUsername: LicenseServerFactory.TelegramBotUsername);
        using var client = factory.CreateClient();

        var (status, body) = await TestHelpers.SendJsonAsync(client, HttpMethod.Get,
            "/v1/public/telegram/config", null);

        Assert.Equal(200, status);
        Assert.True(body.GetProperty("enabled").GetBoolean());
        Assert.Equal(LicenseServerFactory.TelegramBotUsername,
            body.GetProperty("botUsername").GetString());
        Assert.DoesNotContain("token", body.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task IssueForTelegramAsync(HttpClient client, long purchaseId,
        long telegramUserId)
    {
        var (status, _) = await TestHelpers.SendTributeAsync(client, new
        {
            name = "new_digital_product",
            created_at = "2026-12-08T10:00:00.000Z",
            payload = new
            {
                product_id = 123,
                product_name = "RabbitRDP Pro",
                amount = 120000,
                currency = "rub",
                purchase_id = purchaseId,
                telegram_user_id = telegramUserId,
                telegram_username = "buyer" + telegramUserId,
            },
        });
        Assert.Equal(200, status);
    }
}
