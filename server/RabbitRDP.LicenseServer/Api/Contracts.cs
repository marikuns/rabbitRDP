namespace RabbitRDP.LicenseServer.Api;

public sealed class AdminIssueRequest
{
    public string? Email { get; set; }
    public string? Edition { get; set; }
    public long? AmountRub { get; set; }
}

/// <summary>Issues a key for an existing record that has none (e.g. an unmapped Tribute product).</summary>
public sealed class AdminIssueForKeyRequest
{
    public string? Edition { get; set; }
}

/// <summary>Re-sends the key; an explicit address overrides the stored one.</summary>
public sealed class AdminEmailRequest
{
    public string? Email { get; set; }
}

public sealed class PaymentWebhookRequest
{
    public string PaymentId { get; set; } = "";
    public string Email { get; set; } = "";
    public string? Edition { get; set; }
    public long? AmountRub { get; set; }
}
