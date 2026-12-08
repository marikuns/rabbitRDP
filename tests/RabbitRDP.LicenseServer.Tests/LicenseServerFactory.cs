using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RabbitRDP.Licensing;
using RabbitRDP.LicenseServer.Data;
using RabbitRDP.LicenseServer.Mail;
using RabbitRDP.LicenseServer.Security;

namespace RabbitRDP.LicenseServer.Tests;

/// <summary>Runs the real server against an isolated SQLite file and a throwaway signing key.</summary>
public sealed class LicenseServerFactory : WebApplicationFactory<Program>
{
    public const string AdminToken = "test-admin-token";
    public const string WebhookSecret = "test-webhook-secret";
    public const string TributeApiKey = "test-tribute-key";
    public const string TelegramBotToken = "123456:test-bot-token";
    public const string TelegramBotUsername = "rabbitrdp_test_bot";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rabbitrdp-server-tests",
        Guid.NewGuid().ToString("N"));
    private readonly string _signingKeyPath;
    private readonly string _kid;
    private readonly string? _tributeApiKey;
    private readonly string? _telegramBotToken;
    private readonly string? _telegramBotUsername;
    private readonly bool _useRecordingMailer;

    public LicenseServerFactory(string kid = "test", string? tributeApiKey = TributeApiKey,
        string? telegramBotToken = null, string? telegramBotUsername = null,
        bool useRecordingMailer = false)
    {
        _kid = kid;
        _tributeApiKey = tributeApiKey;
        _telegramBotToken = telegramBotToken;
        _telegramBotUsername = telegramBotUsername;
        _useRecordingMailer = useRecordingMailer;

        Directory.CreateDirectory(_root);
        _signingKeyPath = Path.Combine(_root, "signing-key.pem");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        File.WriteAllText(_signingKeyPath, key.ExportECPrivateKeyPem());
    }

    public string DatabasePath => Path.Combine(_root, "license-server.db");

    public RecordingKeyMailer Mailer { get; } = new();

    public LicenseRepository Repository => Services.GetRequiredService<LicenseRepository>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["LicenseServer:DatabasePath"] = DatabasePath,
                ["LicenseServer:SigningKeyPath"] = _signingKeyPath,
                ["LicenseServer:SigningKeyId"] = _kid,
                ["LicenseServer:AdminToken"] = AdminToken,
                ["LicenseServer:WebhookSecret"] = WebhookSecret,
                ["LicenseServer:ProPriceRub"] = "500",
                ["LicenseServer:VipPriceRub"] = "1500",
                ["LicenseServer:Tribute:ApiKey"] = _tributeApiKey ?? "",
                ["LicenseServer:Tribute:Products:456"] = "vip",
                ["LicenseServer:Telegram:BotToken"] = _telegramBotToken ?? "",
                ["LicenseServer:Telegram:BotUsername"] = _telegramBotUsername ?? "",
                ["LicenseServer:Telegram:AuthMaxAgeSeconds"] = "3600",
            };
            configuration.AddInMemoryCollection(settings);
        });

        if (_useRecordingMailer)
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IKeyMailer>();
                services.AddSingleton<IKeyMailer>(Mailer);
            });
        }
    }

    /// <summary>Verifier built from the public half of the server's actual signing key.</summary>
    public LicenseVerifier CreateVerifier()
    {
        var issuer = Services.GetRequiredService<LicenseIssuer>();
        var publicKey = ECDsa.Create();
        publicKey.ImportSubjectPublicKeyInfo(Convert.FromBase64String(issuer.PublicKeyBase64), out _);
        return new LicenseVerifier(new Dictionary<string, ECDsa> { [issuer.Kid] = publicKey });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch
        {
            // Best effort.
        }
    }
}

/// <summary>Captures emails instead of using a real SMTP server.</summary>
public sealed class RecordingKeyMailer : IKeyMailer
{
    public List<KeyMailMessage> Sent { get; } = new();

    public bool IsConfigured { get; set; }

    public Exception? Failure { get; set; }

    public Task SendKeyAsync(KeyMailMessage message, CancellationToken cancellationToken = default)
    {
        if (Failure is not null)
            throw Failure;

        Sent.Add(message);
        return Task.CompletedTask;
    }
}
