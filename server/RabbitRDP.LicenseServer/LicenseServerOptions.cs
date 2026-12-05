namespace RabbitRDP.LicenseServer;

/// <summary>Configuration section "LicenseServer". Secrets come from environment variables.</summary>
public sealed class LicenseServerOptions
{
    public string DatabasePath { get; set; } = "data/license-server.db";
    public string SigningKeyPath { get; set; } = "data/signing-key.pem";
    public string SigningKeyId { get; set; } = "k2026a";

    /// <summary>Public HTTPS base URL of the licensing API behind the reverse proxy.</summary>
    public string PublicBaseUrl { get; set; } = "https://lic.rabbitrdp.ru";

    /// <summary>Bearer token for admin endpoints (SUPERRDP_ADMIN_TOKEN).</summary>
    public string AdminToken { get; set; } = "";

    /// <summary>HMAC secret for payment webhooks (SUPERRDP_WEBHOOK_SECRET).</summary>
    public string WebhookSecret { get; set; } = "";

    /// <summary>Suggested Pro donation in rubles.</summary>
    public int ProPriceRub { get; set; } = 500;

    /// <summary>Suggested VIP donation in rubles.</summary>
    public int VipPriceRub { get; set; } = 1500;
}
