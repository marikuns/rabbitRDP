using System.Security.Cryptography;
using RabbitRDP.Licensing;
using RabbitRDP.LicenseServer;
using RabbitRDP.LicenseServer.Api;
using RabbitRDP.LicenseServer.Data;
using RabbitRDP.LicenseServer.Mail;
using RabbitRDP.LicenseServer.Security;

var builder = WebApplication.CreateBuilder(args);

// Options are resolved from DI so integration tests can override configuration
// before the host is built.
builder.Services.AddSingleton(sp =>
{
    var configuration = sp.GetRequiredService<IConfiguration>();
    var environment = sp.GetRequiredService<IHostEnvironment>();
    var options = configuration.GetSection("LicenseServer").Get<LicenseServerOptions>()
                  ?? new LicenseServerOptions();

    options.DatabasePath = ResolvePath(environment.ContentRootPath, options.DatabasePath);
    options.SigningKeyPath = ResolvePath(environment.ContentRootPath, options.SigningKeyPath);

    // The key path and kid are operator hints and win over the section, because
    // appsettings always carries a placeholder path.
    if (Environment.GetEnvironmentVariable("SUPERRDP_SIGNING_KEY_PATH") is { Length: > 0 } signingPath)
        options.SigningKeyPath = ResolvePath(environment.ContentRootPath, signingPath);
    if (Environment.GetEnvironmentVariable("SUPERRDP_SIGNING_KID") is { Length: > 0 } signingKid)
        options.SigningKeyId = signingKid;

    options.AdminToken = SecretOrAlias(options.AdminToken, "SUPERRDP_ADMIN_TOKEN");
    options.WebhookSecret = SecretOrAlias(options.WebhookSecret, "SUPERRDP_WEBHOOK_SECRET");

    // Tribute, Telegram and SMTP are optional: without them the server still issues
    // keys, but the corresponding delivery channel stays disabled.
    options.Tribute ??= new TributeOptions();
    options.Telegram ??= new TelegramOptions();
    options.Smtp ??= new SmtpOptions();
    options.Tribute.ApiKey = SecretOrAlias(options.Tribute.ApiKey, "SUPERRDP_TRIBUTE_API_KEY");
    options.Telegram.BotToken = SecretOrAlias(options.Telegram.BotToken, "SUPERRDP_TELEGRAM_BOT_TOKEN");
    options.Smtp.Password = SecretOrAlias(options.Smtp.Password, "SUPERRDP_SMTP_PASSWORD");

    var development = environment.IsDevelopment();
    options.AdminToken = RequireSecret(options.AdminToken, "SUPERRDP_ADMIN_TOKEN", development,
        "superrdp-development-admin");
    options.WebhookSecret = RequireSecret(options.WebhookSecret, "SUPERRDP_WEBHOOK_SECRET", development,
        "superrdp-development-webhook");

    return options;
});

builder.Services.AddSingleton(sp =>
{
    var options = sp.GetRequiredService<LicenseServerOptions>();
    return new Database(options.DatabasePath);
});

builder.Services.AddSingleton<LicenseRepository>();
builder.Services.AddSingleton(sp =>
{
    var options = sp.GetRequiredService<LicenseServerOptions>();
    var key = LoadSigningKey(options.SigningKeyPath);
    return new LicenseIssuer(key, options.SigningKeyId);
});

// Optional delivery channel: without SMTP keys stay in the admin panel and on /key/.
builder.Services.AddSingleton<IKeyMailer>(sp =>
{
    var options = sp.GetRequiredService<LicenseServerOptions>();
    return options.Smtp.IsConfigured ? new SmtpKeyMailer(options.Smtp) : new NullKeyMailer();
});

var app = builder.Build();

// Fail fast on missing configuration or an unreadable signing key.
var startupOptions = app.Services.GetRequiredService<LicenseServerOptions>();
var startupIssuer = app.Services.GetRequiredService<LicenseIssuer>();
Console.Error.WriteLine($"license database: {startupOptions.DatabasePath}");
Console.Error.WriteLine($"signing key: {startupOptions.SigningKeyPath} (kid={startupIssuer.Kid})");
Console.Error.WriteLine(
    $"tribute webhook: {(string.IsNullOrWhiteSpace(startupOptions.Tribute.ApiKey) ? "disabled" : "enabled")}");
Console.Error.WriteLine(
    $"telegram login: {(string.IsNullOrWhiteSpace(startupOptions.Telegram.BotToken) || string.IsNullOrWhiteSpace(startupOptions.Telegram.BotUsername) ? "disabled" : "enabled")}");
Console.Error.WriteLine(
    $"smtp: {(startupOptions.Smtp.IsConfigured ? "enabled" : "disabled")}");
ValidateSigningKey(startupIssuer);

// "/admin" -> "/admin/" and "/key" -> "/key/" so relative asset URLs resolve.
app.Use((context, next) =>
{
    var path = context.Request.Path;
    if (path.Equals("/admin", StringComparison.OrdinalIgnoreCase) ||
        path.Equals("/key", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.Redirect($"{path.Value}/");
        return Task.CompletedTask;
    }
    return next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/health", () => Results.Ok(new
{
    status = "ok",
    serverTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
    publicBaseUrl = startupOptions.PublicBaseUrl,
    kid = startupIssuer.Kid,
    publicKey = startupIssuer.PublicKeyBase64,
    keyFingerprint = KeyFingerprint(startupIssuer.PublicKeyBase64),
}));

app.MapAdminEndpoints();
app.MapPaymentEndpoints();
app.MapTributeEndpoints();
app.MapPublicEndpoints();

app.Run();

static string ResolvePath(string root, string path) =>
    Path.IsPathRooted(path) ? path : Path.Combine(root, path);

static string SecretOrAlias(string configured, string variable) =>
    string.IsNullOrWhiteSpace(configured)
        ? Environment.GetEnvironmentVariable(variable) is { Length: > 0 } alias ? alias : configured
        : configured;

static string RequireSecret(string value, string variable, bool development, string fallback)
{
    if (!string.IsNullOrWhiteSpace(value))
        return value;

    if (!development)
        throw new InvalidOperationException($"{variable} must be set in production.");

    Console.Error.WriteLine($"WARNING: {variable} is not set, using a development default.");
    return fallback;
}

static ECDsa LoadSigningKey(string path)
{
    if (!File.Exists(path))
        throw new FileNotFoundException(
            $"Signing key not found at '{path}'. Set SUPERRDP_SIGNING_KEY_PATH or create the PEM file.",
            path);

    var key = ECDsa.Create();
    key.ImportFromPem(File.ReadAllText(path));
    if (key.KeySize != 256)
        throw new InvalidOperationException(
            $"Signing key at '{path}' must be P-256 (got {key.KeySize} bits).");

    return key;
}

// A key signed with a key the client does not know can never be verified.
// Fail fast instead of silently producing unusable keys.
static void ValidateSigningKey(LicenseIssuer issuer)
{
    var publicKey = issuer.PublicKeyBase64;
    if (LicensePublicKeys.Default.TryGetValue(issuer.Kid, out var embedded))
    {
        if (!string.Equals(embedded, publicKey, StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"Signing key for kid '{issuer.Kid}' does not match the public key embedded in the client. " +
                "Use the matching key file or rotate the kid together with the client.");
    }
    else
    {
        Console.Error.WriteLine(
            $"WARNING: kid '{issuer.Kid}' is not embedded in the client; keys will be rejected until the app is updated.");
    }

    Console.Error.WriteLine($"signing public key: {publicKey}");
    Console.Error.WriteLine($"signing key fingerprint: {KeyFingerprint(publicKey)}");
}

static string KeyFingerprint(string publicKeyBase64)
{
    var hash = SHA256.HashData(Convert.FromBase64String(publicKeyBase64));
    return Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
}

public partial class Program
{
}
