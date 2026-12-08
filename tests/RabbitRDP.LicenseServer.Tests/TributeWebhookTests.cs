using Xunit;

namespace RabbitRDP.LicenseServer.Tests;

public sealed class TributeWebhookTests
{
    [Fact]
    public async Task Product_purchase_issues_and_stores_a_verifiable_key()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var (status, body) = await TestHelpers.SendTributeAsync(client, ProductEvent());

        Assert.Equal(200, status);
        Assert.Equal("created", body.GetProperty("status").GetString());
        Assert.True(body.GetProperty("hasKey").GetBoolean());

        var record = factory.Repository.FindByPaymentId("tribute:product:1001");
        Assert.NotNull(record);
        Assert.Equal("pro", record!.Edition);
        Assert.Equal(1200, record.AmountRub);
        Assert.Equal("rub", record.Currency);
        Assert.Equal("RabbitRDP Pro", record.ProductName);
        Assert.Equal(777001, record.TelegramUserId);
        Assert.Equal("buyer", record.TelegramUsername);
        Assert.Equal("tribute", record.Source);
        Assert.True(factory.CreateVerifier().Verify(record.LicenseKey).Valid);
    }

    [Fact]
    public async Task Repeated_product_event_is_idempotent_and_keeps_the_key()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var (_, first) = await TestHelpers.SendTributeAsync(client, ProductEvent());
        var record = factory.Repository.FindByPaymentId("tribute:product:1001");

        var (status, second) = await TestHelpers.SendTributeAsync(client, ProductEvent());

        Assert.Equal(200, status);
        Assert.Equal("already_processed", second.GetProperty("status").GetString());
        Assert.Equal(first.GetProperty("donationId").GetString(),
            second.GetProperty("donationId").GetString());
        Assert.Equal(1, factory.Repository.Count(null, null));
        Assert.Equal(record!.LicenseKey,
            factory.Repository.FindByPaymentId("tribute:product:1001")!.LicenseKey);
    }

    [Fact]
    public async Task Rejects_an_invalid_signature()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var (status, body) = await TestHelpers.SendTributeAsync(client, ProductEvent(),
            signature: "deadbeef");

        Assert.Equal(401, status);
        Assert.Equal("invalid_signature", body.GetProperty("error").GetString());
        Assert.Equal(0, factory.Repository.Count(null, null));
    }

    [Fact]
    public async Task Accepts_a_base64_signature()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var (status, _) = await TestHelpers.SendTributeAsync(client, ProductEvent(),
            base64: true);

        Assert.Equal(200, status);
        Assert.Equal(1, factory.Repository.Count(null, null));
    }

    [Fact]
    public async Task Ignores_events_that_are_not_purchases_or_donations()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var (status, body) = await TestHelpers.SendTributeAsync(client, new
        {
            name = "new_subscription",
            created_at = "2026-12-08T10:00:00.000Z",
            payload = new { subscription_id = 1, telegram_user_id = 777001 },
        });

        Assert.Equal(200, status);
        Assert.Equal("ignored", body.GetProperty("status").GetString());
        Assert.Equal(0, factory.Repository.Count(null, null));
    }

    [Fact]
    public async Task Unmapped_product_is_stored_without_a_key()
    {
        using var factory = new LicenseServerFactory();
        using var admin = TestHelpers.Admin(factory);
        using var client = factory.CreateClient();

        var (status, body) = await TestHelpers.SendTributeAsync(client,
            ProductEvent(productId: 999, name: "RabbitRDP Access"));

        Assert.Equal(200, status);
        Assert.Equal("created", body.GetProperty("status").GetString());
        Assert.False(body.GetProperty("hasKey").GetBoolean());

        var record = factory.Repository.FindByPaymentId("tribute:product:1001");
        Assert.NotNull(record);
        Assert.Equal("", record!.Edition);
        Assert.Null(record.LicenseKey);

        var (listStatus, list) = await TestHelpers.SendJsonAsync(admin, HttpMethod.Get,
            "/v1/admin/keys", null);
        Assert.Equal(200, listStatus);
        Assert.False(list.GetProperty("items")[0].GetProperty("hasKey").GetBoolean());
    }

    [Fact]
    public async Task Product_map_wins_over_the_product_name()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        // Product 456 is mapped to vip in the test configuration.
        var (status, body) = await TestHelpers.SendTributeAsync(client,
            ProductEvent(productId: 456, name: "RabbitRDP Pro"));

        Assert.Equal(200, status);
        Assert.Equal("vip", body.GetProperty("edition").GetString());
    }

    [Fact]
    public async Task Vip_in_the_product_name_issues_a_vip_key()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var (status, body) = await TestHelpers.SendTributeAsync(client,
            ProductEvent(productId: 321, name: "RabbitRDP VIP"));

        Assert.Equal(200, status);
        Assert.Equal("vip", body.GetProperty("edition").GetString());
    }

    [Theory]
    [InlineData(50000, "pro", true)]
    [InlineData(150000, "vip", true)]
    [InlineData(10000, "", false)]
    public async Task Donation_edition_depends_on_the_rouble_amount(long amount, string edition,
        bool hasKey)
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var (status, body) = await TestHelpers.SendTributeAsync(client,
            DonationEvent(amount: amount));

        Assert.Equal(200, status);
        Assert.Equal(edition, body.GetProperty("edition").GetString());
        Assert.Equal(hasKey, body.GetProperty("hasKey").GetBoolean());
    }

    [Fact]
    public async Task Donation_without_smtp_records_a_skipped_email()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var (status, body) = await TestHelpers.SendTributeAsync(client, DonationEvent());

        Assert.Equal(200, status);
        var id = body.GetProperty("donationId").GetString()!;
        var record = factory.Repository.FindById(id);
        Assert.NotNull(record);
        Assert.Equal("donor@example.com", record!.Email);
        Assert.Null(record.EmailedAt);
        Assert.Contains(factory.Repository.ListAudit(id), entry => entry.Action == "email-skipped");
    }

    [Fact]
    public async Task Donation_with_smtp_sends_the_key_right_away()
    {
        using var factory = new LicenseServerFactory(useRecordingMailer: true);
        factory.Mailer.IsConfigured = true;
        using var client = factory.CreateClient();

        var (status, body) = await TestHelpers.SendTributeAsync(client, DonationEvent());

        Assert.Equal(200, status);
        var sent = Assert.Single(factory.Mailer.Sent);
        Assert.Equal("donor@example.com", sent.To);
        Assert.Equal("pro", sent.Edition);

        var record = factory.Repository.FindById(body.GetProperty("donationId").GetString()!);
        Assert.NotNull(record!.EmailedAt);
        Assert.Contains(factory.Repository.ListAudit(record.Id),
            entry => entry.Action == "email-sent");
    }

    [Fact]
    public async Task Donation_replay_is_idempotent()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var (_, first) = await TestHelpers.SendTributeAsync(client, DonationEvent());
        var (status, second) = await TestHelpers.SendTributeAsync(client, DonationEvent());

        Assert.Equal(200, status);
        Assert.Equal("already_processed", second.GetProperty("status").GetString());
        Assert.Equal(first.GetProperty("donationId").GetString(),
            second.GetProperty("donationId").GetString());
        Assert.Equal(1, factory.Repository.Count(null, null));
    }

    [Fact]
    public async Task Rejects_everything_when_the_tribute_key_is_missing()
    {
        using var factory = new LicenseServerFactory(tributeApiKey: null);
        using var client = factory.CreateClient();

        var (status, body) = await TestHelpers.SendTributeAsync(client, ProductEvent());

        Assert.Equal(503, status);
        Assert.Equal("tribute_not_configured", body.GetProperty("error").GetString());
        Assert.Equal(0, factory.Repository.Count(null, null));
    }

    [Fact]
    public async Task Rejects_a_product_event_without_purchase_id()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var (status, body) = await TestHelpers.SendTributeAsync(client, new
        {
            name = "new_digital_product",
            created_at = "2026-12-08T10:00:00.000Z",
            payload = new { product_id = 123, product_name = "RabbitRDP Pro" },
        });

        Assert.Equal(400, status);
        Assert.Equal("bad_request", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Accepts_the_dashboard_test_event()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var (status, body) = await TestHelpers.SendTributeAsync(client, new
        {
            test_event = new { message = "test webhook" },
        });

        Assert.Equal(200, status);
        Assert.Equal("test_event", body.GetProperty("reason").GetString());
        Assert.Equal(0, factory.Repository.Count(null, null));
    }

    [Fact]
    public async Task Empty_body_is_accepted_as_a_reachability_probe()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/tribute")
        {
            Content = new StringContent("", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("trbt-signature",
            TestHelpers.Sign(LicenseServerFactory.TributeApiKey, ""));

        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(200, (int)response.StatusCode);
        Assert.Contains("empty_body", text);
        Assert.Equal(0, factory.Repository.Count(null, null));
    }

    [Fact]
    public async Task Accepts_numbers_serialized_as_strings()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var (status, body) = await TestHelpers.SendTributeAsync(client, new
        {
            name = "new_digital_product",
            created_at = "2026-12-08T10:00:00.000Z",
            payload = new
            {
                product_id = "123",
                product_name = "RabbitRDP Pro",
                amount = "120000",
                currency = "rub",
                purchase_id = "1001",
                telegram_user_id = "777001",
            },
        });

        Assert.Equal(200, status);
        Assert.Equal("created", body.GetProperty("status").GetString());
        Assert.True(body.GetProperty("hasKey").GetBoolean());
        Assert.NotNull(factory.Repository.FindByPaymentId("tribute:product:1001"));
    }

    private static object ProductEvent(long purchaseId = 1001, long productId = 123,
        string name = "RabbitRDP Pro", long amount = 120000, string currency = "rub",
        long? telegramUserId = 777001, string? telegramUsername = "buyer") => new
    {
        name = "new_digital_product",
        created_at = "2026-12-08T10:00:00.000Z",
        sent_at = "2026-12-08T10:00:00.100Z",
        payload = new
        {
            product_id = productId,
            product_name = name,
            amount,
            currency,
            purchase_id = purchaseId,
            transaction_id = 55555,
            purchase_created_at = "2026-12-08T10:00:00.000Z",
            trb_user_id = telegramUserId is null ? null : $"T-{telegramUserId}",
            telegram_user_id = telegramUserId,
            telegram_username = telegramUsername,
        },
    };

    private static object DonationEvent(long donationRequestId = 10,
        string name = "Support RabbitRDP", long amount = 50000, string currency = "rub",
        string webAppLink = "https://t.me/tribute/app?startapp=d10",
        string? email = "donor@example.com", long? telegramUserId = 777001) => new
    {
        name = "new_donation",
        created_at = "2026-12-08T11:00:00.000Z",
        sent_at = "2026-12-08T11:00:00.100Z",
        payload = new
        {
            donation_request_id = donationRequestId,
            donation_name = name,
            message = "Спасибо!",
            period = "once",
            amount,
            currency,
            anonymously = false,
            web_app_link = webAppLink,
            email,
            trb_user_id = telegramUserId is null ? null : $"T-{telegramUserId}",
            telegram_user_id = telegramUserId,
            telegram_username = "donor",
        },
    };
}
