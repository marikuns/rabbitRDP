namespace RabbitRDP.LicenseServer;

/// <summary>Configuration section "LicenseServer". Secrets come from environment variables.</summary>
public sealed class LicenseServerOptions
{
    public string DatabasePath { get; set; } = "data/license-server.db";
    public string SigningKeyPath { get; set; } = "data/signing-key.pem";
    public string SigningKeyId { get; set; } = "k2026a";

    /// <summary>Public HTTPS base URL of the licensing API behind the reverse proxy.</summary>
    public string PublicBaseUrl { get; set; } = "https://lic.rabbitrdp.ru";

    /// <summary>Public marketing site used in key emails and the key page.</summary>
    public string SiteUrl { get; set; } = "https://rabbitrdp.ru";

    /// <summary>Bearer token for admin endpoints (SUPERRDP_ADMIN_TOKEN).</summary>
    public string AdminToken { get; set; } = "";

    /// <summary>HMAC secret for payment webhooks (SUPERRDP_WEBHOOK_SECRET).</summary>
    public string WebhookSecret { get; set; } = "";

    /// <summary>Suggested Pro donation in rubles.</summary>
    public int ProPriceRub { get; set; } = 500;

    /// <summary>Suggested VIP donation in rubles.</summary>
    public int VipPriceRub { get; set; } = 1500;

    /// <summary>Tribute webhook and product mapping.</summary>
    public TributeOptions Tribute { get; set; } = new();

    /// <summary>Telegram Login Widget used by the key page.</summary>
    public TelegramOptions Telegram { get; set; } = new();

    /// <summary>Optional SMTP relay for delivering keys by email.</summary>
    public SmtpOptions Smtp { get; set; } = new();
}

public sealed class TributeOptions
{
    /// <summary>Tribute API key; signs webhooks (SUPERRDP_TRIBUTE_API_KEY).</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>Explicit digital product ID to edition map (pro/vip).</summary>
    public Dictionary<string, string> Products { get; set; } = new(StringComparer.Ordinal);
}

public sealed class TelegramOptions
{
    /// <summary>Bot token used to verify Login Widget signatures (SUPERRDP_TELEGRAM_BOT_TOKEN).</summary>
    public string BotToken { get; set; } = "";

    /// <summary>Bot username without '@', rendered into the Login Widget.</summary>
    public string BotUsername { get; set; } = "";

    /// <summary>Maximum accepted age of the Login Widget payload.</summary>
    public int AuthMaxAgeSeconds { get; set; } = 3600;
}

public sealed class SmtpOptions
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public string User { get; set; } = "";

    /// <summary>SMTP password (SUPERRDP_SMTP_PASSWORD).</summary>
    public string Password { get; set; } = "";

    public string From { get; set; } = "";
    public string FromName { get; set; } = "RabbitRDP";
    public bool EnableSsl { get; set; } = true;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(From);
}
