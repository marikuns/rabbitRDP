using System.Text.Json;
using RabbitRDP.Licensing;
using Xunit;

namespace RabbitRDP.LicenseServer.Tests;

public sealed class KeyIssuanceTests
{
    [Fact]
    public async Task Issues_a_verifiable_pro_key()
    {
        using var factory = new LicenseServerFactory();
        using var admin = TestHelpers.Admin(factory);

        var (key, donationId) = await TestHelpers.IssueAsync(admin, "pro");

        var payload = factory.CreateVerifier().Verify(key);
        Assert.True(payload.Valid);
        Assert.Equal("pro", payload.Payload!.Edition);
        Assert.Equal(donationId, payload.Payload.Lid);
        Assert.DoesNotContain("hwid", key, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Issues_a_vip_key_with_vip_features()
    {
        using var factory = new LicenseServerFactory();
        using var admin = TestHelpers.Admin(factory);

        var (key, _) = await TestHelpers.IssueAsync(admin, "vip");

        var payload = factory.CreateVerifier().Verify(key).Payload!;
        Assert.True(payload.IsVip);
        Assert.Contains(LicenseConstants.FeatureEarlyAccess, payload.Features);
        Assert.Contains(LicenseConstants.FeaturePrioritySupport, payload.Features);
    }

    [Fact]
    public async Task Rejects_unknown_edition()
    {
        using var factory = new LicenseServerFactory();
        using var admin = TestHelpers.Admin(factory);

        var (status, body) = await TestHelpers.PostJsonAsync(admin, "/v1/admin/keys",
            new { email = "buyer@example.com", edition = "personal" });

        Assert.Equal(400, status);
        Assert.Equal("bad_edition", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Rejects_missing_email()
    {
        using var factory = new LicenseServerFactory();
        using var admin = TestHelpers.Admin(factory);

        var (status, body) = await TestHelpers.PostJsonAsync(admin, "/v1/admin/keys",
            new { edition = "pro" });

        Assert.Equal(400, status);
        Assert.Equal("bad_email", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Rejects_missing_admin_token()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var (status, _) = await TestHelpers.PostJsonAsync(client, "/v1/admin/keys",
            new { email = "buyer@example.com", edition = "pro" });

        Assert.Equal(401, status);
    }

    [Fact]
    public async Task Lists_and_filters_donations()
    {
        using var factory = new LicenseServerFactory();
        using var admin = TestHelpers.Admin(factory);
        await TestHelpers.IssueAsync(admin, "pro");
        await TestHelpers.IssueAsync(admin, "vip");

        var (status, body) = await TestHelpers.SendJsonAsync(admin, HttpMethod.Get,
            "/v1/admin/keys?edition=vip", null);

        Assert.Equal(200, status);
        Assert.Equal(1, body.GetProperty("total").GetInt32());
        var item = body.GetProperty("items")[0];
        Assert.Equal("vip", item.GetProperty("edition").GetString());
        Assert.Equal(1500, item.GetProperty("amountRub").GetInt64());
    }

    [Fact]
    public async Task Returns_stats()
    {
        using var factory = new LicenseServerFactory();
        using var admin = TestHelpers.Admin(factory);
        await TestHelpers.IssueAsync(admin, "pro");
        await TestHelpers.IssueAsync(admin, "vip", 2000);

        var (status, body) = await TestHelpers.SendJsonAsync(admin, HttpMethod.Get,
            "/v1/admin/stats", null);

        Assert.Equal(200, status);
        Assert.Equal(2, body.GetProperty("total").GetInt32());
        Assert.Equal(1, body.GetProperty("pro").GetInt32());
        Assert.Equal(1, body.GetProperty("vip").GetInt32());
        Assert.Equal(2500, body.GetProperty("amountRub").GetInt64());
    }

    [Fact]
    public async Task Returns_donation_details_with_audit()
    {
        using var factory = new LicenseServerFactory();
        using var admin = TestHelpers.Admin(factory);
        var (_, donationId) = await TestHelpers.IssueAsync(admin, "pro");

        var (status, body) = await TestHelpers.SendJsonAsync(admin, HttpMethod.Get,
            $"/v1/admin/keys/{donationId}", null);

        Assert.Equal(200, status);
        var donation = body.GetProperty("donation");
        Assert.Equal(donationId, donation.GetProperty("id").GetString());
        Assert.True(body.GetProperty("audit").GetArrayLength() >= 1);

        // The key is returned now, so check the signed payload for absent HWID fields
        // instead of scanning the random signature text.
        var key = donation.GetProperty("key").GetString();
        Assert.NotNull(key);
        var payload = factory.CreateVerifier().Verify(key).Payload;
        Assert.NotNull(payload);
        var payloadJson = JsonSerializer.Serialize(payload);
        Assert.DoesNotContain("hwid", payloadJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("seats", payloadJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("offlineUntil", payloadJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Unknown_donation_is_404()
    {
        using var factory = new LicenseServerFactory();
        using var admin = TestHelpers.Admin(factory);

        var (status, _) = await TestHelpers.SendJsonAsync(admin, HttpMethod.Get,
            "/v1/admin/keys/does-not-exist", null);

        Assert.Equal(404, status);
    }
}
