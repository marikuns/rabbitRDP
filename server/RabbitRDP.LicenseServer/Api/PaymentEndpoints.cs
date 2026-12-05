using System.Text.Json;
using RabbitRDP.LicenseServer.Data;
using RabbitRDP.LicenseServer.Security;

namespace RabbitRDP.LicenseServer.Api;

public static class PaymentEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static void MapPaymentEndpoints(this WebApplication app)
    {
        app.MapPost("/webhooks/payments/{provider}", HandlePayment);
    }

    private static async Task<IResult> HandlePayment(string provider, HttpContext context,
        LicenseRepository repository, LicenseIssuer issuer, LicenseServerOptions options)
    {
        using var reader = new StreamReader(context.Request.Body);
        var body = await reader.ReadToEndAsync();

        var signature = context.Request.Headers["X-Signature"].ToString();
        if (!AdminAuth.IsWebhookSignatureValid(options.WebhookSecret, body, signature))
            return ApiResults.Error("invalid_signature", "Неверная подпись вебхука.", 401);

        PaymentWebhookRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<PaymentWebhookRequest>(body, JsonOptions);
        }
        catch (JsonException)
        {
            return ApiResults.Error("bad_request", "Некорректное тело вебхука.", 400);
        }

        if (request is null || string.IsNullOrWhiteSpace(request.PaymentId) ||
            !ApiResults.IsValidEmail(request.Email))
        {
            return ApiResults.Error("bad_request", "Нужны paymentId и корректный email.", 400);
        }

        var edition = string.IsNullOrWhiteSpace(request.Edition) ? "" : request.Edition.Trim();
        if (!ApiResults.IsValidEdition(edition))
            return ApiResults.Error("bad_edition", "Поддерживаются редакции pro и vip.", 400);

        var amount = request.AmountRub ?? (edition == "vip"
            ? options.VipPriceRub
            : options.ProPriceRub);
        if (amount < 0)
            return ApiResults.Error("bad_amount", "Сумма не может быть отрицательной.", 400);

        var now = ApiResults.Now();
        var (donation, created) = repository.CreatePaid(provider, request.PaymentId,
            request.Email.Trim(), edition, amount, now);
        if (donation is null)
            return ApiResults.Error("storage_error", "Не удалось сохранить платёж.", 500);

        var key = issuer.Issue(donation, donation.CreatedAt);

        return Results.Ok(new
        {
            status = created ? "created" : "already_processed",
            donationId = donation.Id,
            edition = donation.Edition,
            amountRub = donation.AmountRub,
            key,
            serverTime = now,
        });
    }
}
