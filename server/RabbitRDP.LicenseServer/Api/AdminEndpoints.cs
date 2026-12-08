using RabbitRDP.LicenseServer.Data;
using RabbitRDP.LicenseServer.Mail;
using RabbitRDP.LicenseServer.Security;

namespace RabbitRDP.LicenseServer.Api;

public static class AdminEndpoints
{
    public static void MapAdminEndpoints(this WebApplication app)
    {
        app.MapPost("/v1/admin/keys", HandleIssue);
        app.MapGet("/v1/admin/keys", HandleList);
        app.MapGet("/v1/admin/keys/{id}", HandleStatus);
        app.MapPost("/v1/admin/keys/{id}/issue", HandleIssueFor);
        app.MapPost("/v1/admin/keys/{id}/email", HandleEmail);
        app.MapGet("/v1/admin/stats", HandleStats);
    }

    private static IResult HandleIssue(AdminIssueRequest request, HttpContext context,
        LicenseRepository repository, LicenseIssuer issuer, LicenseServerOptions options)
    {
        if (!AdminAuth.IsAuthorized(context, options.AdminToken))
            return ApiResults.Error("unauthorized", "Требуется токен администратора.", 401);

        if (!ApiResults.IsValidEmail(request.Email))
            return ApiResults.Error("bad_email", "Укажите корректный email.", 400);

        var edition = string.IsNullOrWhiteSpace(request.Edition) ? "" : request.Edition.Trim();
        if (!ApiResults.IsValidEdition(edition))
            return ApiResults.Error("bad_edition", "Поддерживаются редакции pro и vip.", 400);

        var amount = request.AmountRub ?? (edition == "vip"
            ? options.VipPriceRub
            : options.ProPriceRub);
        if (amount < 0)
            return ApiResults.Error("bad_amount", "Сумма не может быть отрицательной.", 400);

        var now = ApiResults.Now();
        var donation = repository.Create(request.Email!.Trim(), edition, null, amount, "admin", now);
        var key = issuer.Issue(donation, now);
        repository.SetIssued(donation.Id, edition, key, now);

        return Results.Ok(new
        {
            key,
            donationId = donation.Id,
            edition,
            amountRub = amount,
            serverTime = now,
        });
    }

    private static IResult HandleList(HttpContext context, LicenseRepository repository,
        LicenseServerOptions options)
    {
        if (!AdminAuth.IsAuthorized(context, options.AdminToken))
            return ApiResults.Error("unauthorized", "Требуется токен администратора.", 401);

        var query = context.Request.Query["query"].ToString();
        var edition = context.Request.Query["edition"].ToString();
        var limit = ParseInt(context.Request.Query["limit"], 50, 1, 200);
        var offset = ParseInt(context.Request.Query["offset"], 0, 0, int.MaxValue);

        var total = repository.Count(query, edition);
        var items = repository.List(query, edition, offset, limit)
            .Select(donation => new
            {
                id = donation.Id,
                email = donation.Email,
                edition = donation.Edition,
                amountRub = donation.AmountRub,
                source = donation.Source,
                createdAt = donation.CreatedAt,
                hasKey = !string.IsNullOrWhiteSpace(donation.LicenseKey),
                productName = donation.ProductName,
                currency = donation.Currency,
                telegramUsername = donation.TelegramUsername,
                emailedAt = donation.EmailedAt,
            })
            .ToList();

        return Results.Ok(new
        {
            total,
            limit,
            offset,
            items,
            serverTime = ApiResults.Now(),
        });
    }

    private static IResult HandleStats(HttpContext context, LicenseRepository repository,
        LicenseServerOptions options)
    {
        if (!AdminAuth.IsAuthorized(context, options.AdminToken))
            return ApiResults.Error("unauthorized", "Требуется токен администратора.", 401);

        var stats = repository.GetStats();
        return Results.Ok(new
        {
            total = stats.Total,
            pro = stats.Pro,
            vip = stats.Vip,
            amountRub = stats.AmountRub,
            serverTime = ApiResults.Now(),
        });
    }

    private static IResult HandleStatus(string id, HttpContext context,
        LicenseRepository repository, LicenseServerOptions options)
    {
        if (!AdminAuth.IsAuthorized(context, options.AdminToken))
            return ApiResults.Error("unauthorized", "Требуется токен администратора.", 401);

        var donation = repository.FindById(id);
        if (donation is null)
            return ApiResults.Error("donation_not_found", "Запись не найдена.", 404);

        var audit = repository.ListAudit(id).Select(entry => new
        {
            at = entry.CreatedAt,
            action = entry.Action,
            details = entry.Details,
        }).ToList();

        return Results.Ok(new
        {
            donation = new
            {
                id = donation.Id,
                email = donation.Email,
                edition = donation.Edition,
                paymentId = donation.PaymentId,
                amountRub = donation.AmountRub,
                source = donation.Source,
                createdAt = donation.CreatedAt,
                key = donation.LicenseKey,
                productName = donation.ProductName,
                currency = donation.Currency,
                telegram = donation.TelegramUserId is null
                    ? null
                    : new
                    {
                        id = donation.TelegramUserId,
                        username = donation.TelegramUsername,
                    },
                emailedAt = donation.EmailedAt,
            },
            audit,
            serverTime = ApiResults.Now(),
        });
    }

    private static IResult HandleIssueFor(string id, AdminIssueForKeyRequest request,
        HttpContext context, LicenseRepository repository, LicenseIssuer issuer,
        LicenseServerOptions options)
    {
        if (!AdminAuth.IsAuthorized(context, options.AdminToken))
            return ApiResults.Error("unauthorized", "Требуется токен администратора.", 401);

        var donation = repository.FindById(id);
        if (donation is null)
            return ApiResults.Error("donation_not_found", "Запись не найдена.", 404);

        if (!string.IsNullOrWhiteSpace(donation.LicenseKey))
            return ApiResults.Error("key_exists", "Ключ для этой записи уже выпущен.", 409);

        var edition = string.IsNullOrWhiteSpace(request.Edition)
            ? donation.Edition
            : request.Edition.Trim();
        if (!ApiResults.IsValidEdition(edition))
            return ApiResults.Error("bad_edition", "Поддерживаются редакции pro и vip.", 400);

        var now = ApiResults.Now();
        var key = issuer.Issue(donation with { Edition = edition }, now);
        if (!repository.SetIssued(donation.Id, edition, key, now))
            return ApiResults.Error("key_exists", "Ключ для этой записи уже выпущен.", 409);

        return Results.Ok(new
        {
            key,
            donationId = donation.Id,
            edition,
            serverTime = now,
        });
    }

    private static async Task<IResult> HandleEmail(string id, AdminEmailRequest request,
        HttpContext context, LicenseRepository repository, IKeyMailer mailer,
        LicenseServerOptions options)
    {
        if (!AdminAuth.IsAuthorized(context, options.AdminToken))
            return ApiResults.Error("unauthorized", "Требуется токен администратора.", 401);

        if (!mailer.IsConfigured)
            return ApiResults.Error("smtp_not_configured", "SMTP не настроен.", 409);

        var donation = repository.FindById(id);
        if (donation is null)
            return ApiResults.Error("donation_not_found", "Запись не найдена.", 404);

        if (string.IsNullOrWhiteSpace(donation.LicenseKey))
            return ApiResults.Error("no_key", "Сначала выпустите ключ.", 409);

        var target = string.IsNullOrWhiteSpace(request.Email)
            ? donation.Email
            : request.Email.Trim();
        if (!ApiResults.IsValidEmail(target))
            return ApiResults.Error("bad_email", "Укажите корректный email.", 400);

        var now = ApiResults.Now();
        if (!string.Equals(target, donation.Email, StringComparison.OrdinalIgnoreCase))
            repository.UpdateEmail(donation.Id, target);

        var record = donation with { Email = target };
        try
        {
            await mailer.SendKeyAsync(KeyDelivery.Message(record, options));
        }
        catch (Exception exception)
        {
            repository.Audit(donation.Id, "email-failed", exception.GetType().Name, now);
            return ApiResults.Error("email_failed", "Не удалось отправить письмо.", 502);
        }

        repository.SetEmailedAt(donation.Id, now);
        repository.Audit(donation.Id, "email-sent", KeyDelivery.Mask(target), now);

        return Results.Ok(new
        {
            status = "sent",
            email = target,
            emailedAt = now,
            serverTime = now,
        });
    }

    private static int ParseInt(string? value, int fallback, int min, int max) =>
        int.TryParse(value, out var parsed) ? Math.Clamp(parsed, min, max) : fallback;
}
