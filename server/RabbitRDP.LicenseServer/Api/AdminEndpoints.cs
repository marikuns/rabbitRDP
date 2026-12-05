using RabbitRDP.LicenseServer.Data;
using RabbitRDP.LicenseServer.Security;

namespace RabbitRDP.LicenseServer.Api;

public static class AdminEndpoints
{
    public static void MapAdminEndpoints(this WebApplication app)
    {
        app.MapPost("/v1/admin/keys", HandleIssue);
        app.MapGet("/v1/admin/keys", HandleList);
        app.MapGet("/v1/admin/keys/{id}", HandleStatus);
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
            },
            audit,
            serverTime = ApiResults.Now(),
        });
    }

    private static int ParseInt(string? value, int fallback, int min, int max) =>
        int.TryParse(value, out var parsed) ? Math.Clamp(parsed, min, max) : fallback;
}
