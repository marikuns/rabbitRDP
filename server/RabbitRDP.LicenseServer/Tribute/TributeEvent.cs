using System.Text.Json.Serialization;

namespace RabbitRDP.LicenseServer.Tribute;

/// <summary>Envelope of every Tribute webhook: <c>{ name, created_at, sent_at, payload }</c>.</summary>
public sealed class TributeEvent
{
    public const string NewDigitalProduct = "new_digital_product";
    public const string NewDonation = "new_donation";

    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("created_at")] public string? CreatedAt { get; set; }
    [JsonPropertyName("sent_at")] public string? SentAt { get; set; }
    [JsonPropertyName("payload")] public TributePayload? Payload { get; set; }
}

/// <summary>
/// Union of the fields used by <c>new_digital_product</c> and <c>new_donation</c>.
/// Other events carry different fields and are ignored before payload access.
/// </summary>
public sealed class TributePayload
{
    // Digital product
    [JsonPropertyName("product_id")] public long? ProductId { get; set; }
    [JsonPropertyName("product_name")] public string? ProductName { get; set; }
    [JsonPropertyName("purchase_id")] public long? PurchaseId { get; set; }
    [JsonPropertyName("transaction_id")] public long? TransactionId { get; set; }
    [JsonPropertyName("purchase_created_at")] public string? PurchaseCreatedAt { get; set; }

    // Donation
    [JsonPropertyName("donation_request_id")] public long? DonationRequestId { get; set; }
    [JsonPropertyName("donation_name")] public string? DonationName { get; set; }
    [JsonPropertyName("message")] public string? Message { get; set; }
    [JsonPropertyName("period")] public string? Period { get; set; }
    [JsonPropertyName("anonymously")] public bool? Anonymously { get; set; }
    [JsonPropertyName("web_app_link")] public string? WebAppLink { get; set; }

    // Common
    [JsonPropertyName("amount")] public long? Amount { get; set; }
    [JsonPropertyName("currency")] public string? Currency { get; set; }
    [JsonPropertyName("email")] public string? Email { get; set; }
    [JsonPropertyName("trb_user_id")] public string? TrbUserId { get; set; }
    [JsonPropertyName("telegram_user_id")] public long? TelegramUserId { get; set; }
    [JsonPropertyName("telegram_username")] public string? TelegramUsername { get; set; }
}
