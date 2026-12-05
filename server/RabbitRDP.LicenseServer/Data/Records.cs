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
