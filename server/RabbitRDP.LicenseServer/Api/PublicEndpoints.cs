using System.Text.Json;
using RabbitRDP.LicenseServer.Data;
using RabbitRDP.LicenseServer.Security;

namespace RabbitRDP.LicenseServer.Api;

/// <summary>
/// Public key retrieval for buyers: Telegram Login verification and their issued keys.
/// Everything else stays behind the admin allowlist.
/// </summary>
public static class PublicEndpoints
{
    public static void MapPublicEndpoints(this WebApplication app)
    {
        app.MapGet("/v1/public/telegram/config", HandleConfig);
        app.MapPost("/v1/public/telegram/keys", HandleKeys);
    }

    private static IResult HandleConfig(LicenseServerOptions options) => Results.Ok(new
    {
        botUsername = options.Telegram.BotUsername,
        enabled = !string.IsNullOrWhiteSpace(options.Telegram.BotToken) &&
                  !string.IsNullOrWhiteSpace(options.Telegram.BotUsername),
    });

    private static async Task<IResult> HandleKeys(HttpContext context, LicenseRepository repository,
        LicenseServerOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Telegram.BotToken))
            return ApiResults.Error("telegram_not_configured",
                "Вход через Telegram не настроен.", 503);

        if (!context.Request.HasJsonContentType())
            return ApiResults.Error("bad_request", "Ожидается JSON с данными входа.", 400);

        Dictionary<string, JsonElement>? payload;
        try
        {
            payload = await context.Request.ReadFromJsonAsync<Dictionary<string, JsonElement>>();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return ApiResults.Error("bad_request", "Некорректные данные входа.", 400);
        }

        if (payload is null || payload.Count == 0)
            return ApiResults.Error("bad_request", "Нет данных входа.", 400);

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in payload)
        {
            fields[key] = value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? ""
                : value.GetRawText();
        }

        var verification = TelegramLoginVerifier.Verify(options.Telegram.BotToken, fields,
            ApiResults.Now(), options.Telegram.AuthMaxAgeSeconds);

        if (!verification.Valid)
        {
            return verification.Error == TelegramLoginVerifier.StaleAuth
                ? ApiResults.Error("stale_auth", "Сессия входа устарела, войдите заново.", 401)
                : ApiResults.Error("invalid_signature", "Не удалось проверить вход через Telegram.", 401);
        }

        var keys = repository.ListKeysByTelegramUserId(verification.UserId)
            .Select(record => new
            {
                key = record.LicenseKey,
                edition = record.Edition,
                productName = record.ProductName,
                createdAt = record.CreatedAt,
            })
            .ToList();

        return Results.Ok(new
        {
            user = new { id = verification.UserId, username = verification.Username },
            keys,
            serverTime = ApiResults.Now(),
        });
    }
}
