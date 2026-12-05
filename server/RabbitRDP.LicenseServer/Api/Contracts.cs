namespace RabbitRDP.LicenseServer.Api;

public sealed class AdminIssueRequest
{
    public string? Email { get; set; }
    public string? Edition { get; set; }
    public long? AmountRub { get; set; }
}

public sealed class PaymentWebhookRequest
{
    public string PaymentId { get; set; } = "";
    public string Email { get; set; } = "";
    public string? Edition { get; set; }
    public long? AmountRub { get; set; }
}
