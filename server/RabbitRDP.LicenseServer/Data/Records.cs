namespace RabbitRDP.LicenseServer.Data;

/// <summary>A one-time donation that owns a signed Pro/VIP key.</summary>
public sealed record DonationRecord
{
    public string Id { get; init; } = "";
    public string Email { get; init; } = "";
    public string Edition { get; init; } = "";
    public string? PaymentId { get; init; }
    public long AmountRub { get; init; }
    public string Source { get; init; } = "";
    public long CreatedAt { get; init; }

    /// <summary>Signed key issued for this record; null until a key is issued.</summary>
    public string? LicenseKey { get; init; }

    /// <summary>Telegram buyer id reported by the payment provider.</summary>
    public long? TelegramUserId { get; init; }

    public string? TelegramUsername { get; init; }

    /// <summary>Digital product or donation name, for the operator.</summary>
    public string? ProductName { get; init; }

    /// <summary>Original payment currency (rub/usd/eur); null for legacy records.</summary>
    public string? Currency { get; init; }

    /// <summary>Unix time the key was emailed; null when no mail was sent.</summary>
    public long? EmailedAt { get; init; }
}

public sealed record DonationStats(int Total, int Pro, int Vip, long AmountRub);

public sealed record AuditRecord
{
    public string Id { get; init; } = "";
    public string? DonationId { get; init; }
    public string Action { get; init; } = "";
    public long CreatedAt { get; init; }
    public string? Details { get; init; }
}
