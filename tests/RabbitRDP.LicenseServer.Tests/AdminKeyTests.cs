using Xunit;

namespace RabbitRDP.LicenseServer.Tests;

public sealed class AdminKeyTests
{
    [Fact]
    public async Task Admin_issue_persists_the_key_in_the_record()
    {
        using var factory = new LicenseServerFactory();
        using var admin = TestHelpers.Admin(factory);

        var (key, donationId) = await TestHelpers.IssueAsync(admin, "pro");

        var (status, body) = await TestHelpers.SendJsonAsync(admin, HttpMethod.Get,
            $"/v1/admin/keys/{donationId}", null);

        Assert.Equal(200, status);
        Assert.Equal(key, body.GetProperty("donation").GetProperty("key").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null,
            body.GetProperty("donation").GetProperty("emailedAt").ValueKind);
    }

    [Fact]
    public async Task Issue_for_a_pending_record_stores_a_verifiable_key()
    {
        using var factory = new LicenseServerFactory();
        using var admin = TestHelpers.Admin(factory);
        using var client = factory.CreateClient();
        var donationId = await CreatePendingProductAsync(client, purchaseId: 3001);

        var (status, body) = await TestHelpers.PostJsonAsync(admin,
            $"/v1/admin/keys/{donationId}/issue", new { edition = "vip" });

        Assert.Equal(200, status);
        Assert.Equal("vip", body.GetProperty("edition").GetString());
        Assert.True(factory.CreateVerifier().Verify(body.GetProperty("key").GetString()).Valid);

        var (_, detail) = await TestHelpers.SendJsonAsync(admin, HttpMethod.Get,
            $"/v1/admin/keys/{donationId}", null);
        Assert.Equal(body.GetProperty("key").GetString(),
            detail.GetProperty("donation").GetProperty("key").GetString());

        var (againStatus, again) = await TestHelpers.PostJsonAsync(admin,
            $"/v1/admin/keys/{donationId}/issue", new { edition = "pro" });
        Assert.Equal(409, againStatus);
        Assert.Equal("key_exists", again.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Issue_for_a_pending_record_rejects_an_unknown_edition()
    {
        using var factory = new LicenseServerFactory();
        using var admin = TestHelpers.Admin(factory);
        using var client = factory.CreateClient();
        var donationId = await CreatePendingProductAsync(client, purchaseId: 3002);

        var (status, body) = await TestHelpers.PostJsonAsync(admin,
            $"/v1/admin/keys/{donationId}/issue", new { edition = "business" });

        Assert.Equal(400, status);
        Assert.Equal("bad_edition", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Email_without_smtp_is_rejected()
    {
        using var factory = new LicenseServerFactory();
        using var admin = TestHelpers.Admin(factory);
        var (_, donationId) = await TestHelpers.IssueAsync(admin, "pro");

        var (status, body) = await TestHelpers.PostJsonAsync(admin,
            $"/v1/admin/keys/{donationId}/email", new { email = (string?)null });

        Assert.Equal(409, status);
        Assert.Equal("smtp_not_configured", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Email_sends_the_key_and_marks_the_record()
    {
        using var factory = new LicenseServerFactory(useRecordingMailer: true);
        factory.Mailer.IsConfigured = true;
        using var admin = TestHelpers.Admin(factory);
        using var client = factory.CreateClient();
        var donationId = await CreateDonationAsync(client);

        // The webhook already tried to email the key; this test covers the manual resend.
        factory.Mailer.Sent.Clear();

        var (status, body) = await TestHelpers.PostJsonAsync(admin,
            $"/v1/admin/keys/{donationId}/email", new { email = (string?)null });

        Assert.Equal(200, status);
        Assert.Equal("donor@example.com", body.GetProperty("email").GetString());
        var sent = Assert.Single(factory.Mailer.Sent);
        Assert.Equal("donor@example.com", sent.To);
        Assert.StartsWith("RBRDP-", sent.Key);
        Assert.Equal("pro", sent.Edition);
        Assert.EndsWith("/key/", sent.KeyPageUrl);

        var record = factory.Repository.FindById(donationId);
        Assert.NotNull(record!.EmailedAt);
    }

    [Fact]
    public async Task Email_requires_a_key()
    {
        using var factory = new LicenseServerFactory(useRecordingMailer: true);
        factory.Mailer.IsConfigured = true;
        using var admin = TestHelpers.Admin(factory);
        using var client = factory.CreateClient();
        var donationId = await CreatePendingProductAsync(client, purchaseId: 3003);

        var (status, body) = await TestHelpers.PostJsonAsync(admin,
            $"/v1/admin/keys/{donationId}/email", new { email = "buyer@example.com" });

        Assert.Equal(409, status);
        Assert.Equal("no_key", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Email_override_is_stored_on_the_record()
    {
        using var factory = new LicenseServerFactory(useRecordingMailer: true);
        factory.Mailer.IsConfigured = true;
        using var admin = TestHelpers.Admin(factory);
        using var client = factory.CreateClient();
        var donationId = await CreatePendingProductAsync(client, purchaseId: 3004);
        await TestHelpers.PostJsonAsync(admin, $"/v1/admin/keys/{donationId}/issue",
            new { edition = "pro" });

        var (status, _) = await TestHelpers.PostJsonAsync(admin,
            $"/v1/admin/keys/{donationId}/email", new { email = "override@example.com" });

        Assert.Equal(200, status);
        var record = factory.Repository.FindById(donationId);
        Assert.Equal("override@example.com", record!.Email);
        Assert.Single(factory.Mailer.Sent);
    }

    private static async Task<string> CreatePendingProductAsync(HttpClient client, long purchaseId)
    {
        var (status, body) = await TestHelpers.SendTributeAsync(client, new
        {
            name = "new_digital_product",
            created_at = "2026-12-08T10:00:00.000Z",
            payload = new
            {
                product_id = 999,
                product_name = "RabbitRDP Access",
                amount = 120000,
                currency = "rub",
                purchase_id = purchaseId,
                telegram_user_id = 777001,
            },
        });
        Assert.Equal(200, status);
        Assert.False(body.GetProperty("hasKey").GetBoolean());
        return body.GetProperty("donationId").GetString()!;
    }

    private static async Task<string> CreateDonationAsync(HttpClient client)
    {
        var (status, body) = await TestHelpers.SendTributeAsync(client, new
        {
            name = "new_donation",
            created_at = "2026-12-08T11:00:00.000Z",
            payload = new
            {
                donation_request_id = 55,
                donation_name = "Support RabbitRDP",
                period = "once",
                amount = 50000,
                currency = "rub",
                anonymously = false,
                web_app_link = "https://t.me/tribute/app?startapp=d55",
                email = "donor@example.com",
                telegram_user_id = 777001,
            },
        });
        Assert.Equal(200, status);
        Assert.True(body.GetProperty("hasKey").GetBoolean());
        return body.GetProperty("donationId").GetString()!;
    }
}
