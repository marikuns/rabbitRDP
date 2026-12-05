using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RabbitRDP.Licensing;
using RabbitRDP.LicenseServer.Data;
using RabbitRDP.LicenseServer.Security;

namespace RabbitRDP.LicenseServer.Tests;

/// <summary>Runs the real server against an isolated SQLite file and a throwaway signing key.</summary>
public sealed class LicenseServerFactory : WebApplicationFactory<Program>
{
    public const string AdminToken = "test-admin-token";
    public const string WebhookSecret = "test-webhook-secret";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rabbitrdp-server-tests",
        Guid.NewGuid().ToString("N"));
    private readonly string _signingKeyPath;
    private readonly string _kid;

    public LicenseServerFactory(string kid = "test")
    {
        _kid = kid;
        Directory.CreateDirectory(_root);
        _signingKeyPath = Path.Combine(_root, "signing-key.pem");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        File.WriteAllText(_signingKeyPath, key.ExportECPrivateKeyPem());
    }

    public string DatabasePath => Path.Combine(_root, "license-server.db");

    public LicenseRepository Repository => Services.GetRequiredService<LicenseRepository>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["LicenseServer:DatabasePath"] = DatabasePath,
                ["LicenseServer:SigningKeyPath"] = _signingKeyPath,
                ["LicenseServer:SigningKeyId"] = _kid,
                ["LicenseServer:AdminToken"] = AdminToken,
                ["LicenseServer:WebhookSecret"] = WebhookSecret,
                ["LicenseServer:ProPriceRub"] = "500",
                ["LicenseServer:VipPriceRub"] = "1500",
            });
        });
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
