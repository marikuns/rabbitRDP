using System.Text;
using System.Text.Json;
using RabbitRDP.LicenseServer.Data;
using RabbitRDP.LicenseServer.Mail;
using RabbitRDP.LicenseServer.Security;
using RabbitRDP.LicenseServer.Tribute;

namespace RabbitRDP.LicenseServer.Api;

/// <summary>
/// Tribute webhook: digital product purchases and one-time donations.
/// Always answers 200 for a well-formed signed event so Tribute stops retrying.
/// </summary>
public static class TributeEndpoints
{
    private const string ProductSource = "tribute";
    private const string DonationSource = "tribute-donation";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        // Tribute occasionally serializes ids as strings; accept both forms.
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
    };

    public static void MapTributeEndpoints(this WebApplication app)
    {
        app.MapPost("/webhooks/tribute", Handle);
    }

    private static async Task<IResult> Handle(HttpContext context, LicenseRepository repository,
        LicenseIssuer issuer, LicenseServerOptions options, IKeyMailer mailer,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("TributeWebhook");
        using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync();

        if (string.IsNullOrWhiteSpace(options.Tribute.ApiKey))
            return ApiResults.Error("tribute_not_configured", "Вебхук Tribute не настроен.", 503);

        var signature = context.Request.Headers["trbt-signature"].ToString();
        if (!AdminAuth.IsWebhookSignatureValid(options.Tribute.ApiKey, body, signature,
                allowBase64: true))
        {
            return ApiResults.Error("invalid_signature", "Неверная подпись вебхука.", 401);
        }

        var now = ApiResults.Now();

        if (string.IsNullOrWhiteSpace(body))
        {
            // A reachability probe from the Tribute dashboard carries no event.
            repository.Audit(null, "tribute-empty", null, now);
            logger.LogInformation("Tribute webhook with an empty body was accepted");
            return Results.Ok(new { status = "ignored", reason = "empty_body" });
        }

        TributeEvent? webhook;
        try
        {
            webhook = JsonSerializer.Deserialize<TributeEvent>(body, JsonOptions);
        }
        catch (JsonException exception)
        {
            logger.LogWarning("Tribute webhook JSON rejected: {Reason}; shape {Shape}",
                exception.Message, DescribeShape(body));
            return ApiResults.Error("bad_request", "Некорректное тело вебхука.", 400);
        }

        if (webhook is null || string.IsNullOrWhiteSpace(webhook.Name))
        {
            // The dashboard "send test event" button posts {"test_event": ...}.
            if (IsTestEvent(body))
            {
                repository.Audit(null, "tribute-test", null, now);
                logger.LogInformation("Tribute test webhook was accepted");
                return Results.Ok(new { status = "ignored", reason = "test_event" });
            }

            logger.LogWarning("Tribute webhook has no event name; shape {Shape}",
                DescribeShape(body));
            return ApiResults.Error("bad_request", "Не указан тип события.", 400);
        }

        if (string.Equals(webhook.Name, TributeEvent.NewDigitalProduct, StringComparison.Ordinal))
            return await HandleProduct(webhook, repository, issuer, options, mailer, now, logger);

        if (string.Equals(webhook.Name, TributeEvent.NewDonation, StringComparison.Ordinal))
            return await HandleDonation(webhook, repository, issuer, options, mailer, now, logger);

        repository.Audit(null, "tribute-ignored", webhook.Name, now);
        logger.LogInformation("Tribute event {EventName} is ignored", webhook.Name);
        return Results.Ok(new { status = "ignored", eventName = webhook.Name });
    }

    /// <summary>True for the dashboard probe: <c>{"test_event": ...}</c> without an event name.</summary>
    private static bool IsTestEvent(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   document.RootElement.TryGetProperty("test_event", out _);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Property names only: enough to diagnose a payload without storing values.</summary>
    private static string DescribeShape(string body)    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return document.RootElement.ValueKind.ToString();

            var top = string.Join(",", document.RootElement.EnumerateObject().Select(p => p.Name));
            if (!document.RootElement.TryGetProperty("payload", out var payload) ||
                payload.ValueKind != JsonValueKind.Object)
            {
                return $"top=[{top}]";
            }

            var nested = string.Join(",", payload.EnumerateObject().Select(p => p.Name));
            return $"top=[{top}] payload=[{nested}]";
        }
        catch (JsonException)
        {
            return "unparsable";
        }
    }

    private static async Task<IResult> HandleProduct(TributeEvent webhook,
        LicenseRepository repository, LicenseIssuer issuer, LicenseServerOptions options,
        IKeyMailer mailer, long now, ILogger logger)
    {
        var payload = webhook.Payload;
        if (payload?.PurchaseId is null)
        {
            logger.LogWarning("Tribute product event without purchase_id; product_id={ProductId}",
                payload?.ProductId);
            return ApiResults.Error("bad_request", "Событие о товаре без purchase_id.", 400);
        }

        var edition = TributeEditionResolver.Resolve(options.Tribute, options.ProPriceRub,
            options.VipPriceRub, payload.ProductId, payload.ProductName, payload.Amount,
            payload.Currency, useAmountThreshold: false) ?? "";
        var email = ApiResults.IsValidEmail(payload.Email) ? payload.Email!.Trim() : "";

        var (donation, created) = repository.CreatePaid(ProductSource,
            $"tribute:product:{payload.PurchaseId.Value}", email, edition,
            TributeEditionResolver.AmountRub(payload.Amount, payload.Currency), now,
            payload.TelegramUserId, NormalizeUsername(payload.TelegramUsername),
            payload.ProductName, NormalizeCurrency(payload.Currency));

        if (donation is null)
            return ApiResults.Error("storage_error", "Не удалось сохранить покупку.", 500);

        var record = donation;
        if (created)
        {
            if (edition.Length > 0)
            {
                var key = issuer.Issue(donation, now);
                repository.SetIssued(donation.Id, edition, key, now);
                record = repository.FindById(donation.Id) ?? donation;
            }
            else
            {
                repository.Audit(donation.Id, "needs-edition",
                    payload.ProductName ?? $"product {payload.ProductId}", now);
                logger.LogInformation("Tribute product {ProductId} has no edition mapping",
                    payload.ProductId);
            }

            await KeyDelivery.DeliverAsync(record, repository, mailer, options, now, logger);
        }

        return Results.Ok(new
        {
            status = created ? "created" : "already_processed",
            donationId = record.Id,
            edition = record.Edition,
            hasKey = !string.IsNullOrWhiteSpace(record.LicenseKey),
            serverTime = now,
        });
    }

    private static async Task<IResult> HandleDonation(TributeEvent webhook,
        LicenseRepository repository, LicenseIssuer issuer, LicenseServerOptions options,
        IKeyMailer mailer, long now, ILogger logger)
    {
        var payload = webhook.Payload;
        if (payload is null)
        {
            logger.LogWarning("Tribute donation event without payload");
            return ApiResults.Error("bad_request", "Событие о донате без payload.", 400);
        }

        var edition = TributeEditionResolver.Resolve(options.Tribute, options.ProPriceRub,
            options.VipPriceRub, null, payload.DonationName, payload.Amount,
            payload.Currency, useAmountThreshold: true) ?? "";
        var email = ApiResults.IsValidEmail(payload.Email) ? payload.Email!.Trim() : "";

        var (donation, created) = repository.CreatePaid(DonationSource,
            BuildDonationId(webhook, payload), email, edition,
            TributeEditionResolver.AmountRub(payload.Amount, payload.Currency), now,
            payload.TelegramUserId, NormalizeUsername(payload.TelegramUsername),
            payload.DonationName, NormalizeCurrency(payload.Currency));

        if (donation is null)
            return ApiResults.Error("storage_error", "Не удалось сохранить донат.", 500);

        var record = donation;
        if (created)
        {
            if (edition.Length > 0)
            {
                var key = issuer.Issue(donation, now);
                repository.SetIssued(donation.Id, edition, key, now);
                record = repository.FindById(donation.Id) ?? donation;
            }
            else
            {
                repository.Audit(donation.Id, "below-threshold",
                    $"{payload.Amount} {NormalizeCurrency(payload.Currency)}", now);
            }

            await KeyDelivery.DeliverAsync(record, repository, mailer, options, now, logger);
        }

        return Results.Ok(new
        {
            status = created ? "created" : "already_processed",
            donationId = record.Id,
            edition = record.Edition,
            hasKey = !string.IsNullOrWhiteSpace(record.LicenseKey),
            serverTime = now,
        });
    }

    /// <summary>Idempotency key: the donation link is unique per donation.</summary>
    private static string BuildDonationId(TributeEvent webhook, TributePayload payload)
    {
        if (!string.IsNullOrWhiteSpace(payload.WebAppLink))
            return $"tribute:donation:{payload.WebAppLink.Trim()}";

        var parts = string.Join('|', webhook.CreatedAt ?? "",
            payload.DonationRequestId?.ToString() ?? "",
            payload.Amount?.ToString() ?? "",
            payload.TrbUserId ?? "");
        return $"tribute:donation:{parts}";
    }

    private static string NormalizeCurrency(string? currency) =>
        string.IsNullOrWhiteSpace(currency) ? "" : currency.Trim().ToLowerInvariant();

    private static string? NormalizeUsername(string? username)
    {
        if (string.IsNullOrWhiteSpace(username))
            return null;
        return username.Trim().TrimStart('@');
    }
}
