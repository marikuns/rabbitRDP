using Microsoft.AspNetCore.Mvc.Testing;
using RabbitRDP.LicenseServer.Mail;
using Xunit;

namespace RabbitRDP.LicenseServer.Tests;

public sealed class KeyPageTests
{
    [Fact]
    public async Task Key_page_and_admin_page_are_served_without_a_token()
    {
        using var factory = new LicenseServerFactory(
            telegramBotToken: LicenseServerFactory.TelegramBotToken,
            telegramBotUsername: LicenseServerFactory.TelegramBotUsername);
        using var client = factory.CreateClient();

        var keyPage = await client.GetAsync("/key/");
        Assert.Equal(200, (int)keyPage.StatusCode);
        var html = await keyPage.Content.ReadAsStringAsync();
        Assert.Contains("id=\"widget\"", html);
        Assert.Contains("id=\"keys\"", html);

        var admin = await client.GetAsync("/admin/");
        Assert.Equal(200, (int)admin.StatusCode);
    }

    [Fact]
    public async Task Key_without_a_slash_redirects_to_the_directory()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });

        var response = await client.GetAsync("/key");

        Assert.Equal(302, (int)response.StatusCode);
        Assert.Equal("/key/", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Admin_assets_are_served()
    {
        using var factory = new LicenseServerFactory();
        using var client = factory.CreateClient();

        var script = await client.GetAsync("/admin/app.js");
        Assert.Equal(200, (int)script.StatusCode);
    }
}

public sealed class KeyMailTemplatesTests
{
    private static readonly KeyMailMessage Message = new(
        "buyer@example.com",
        "RBRDP-AAAAA-BBBBB-CCCCC-DDDDD",
        "vip",
        1_700_000_000,
        "https://lic.rabbitrdp.ru/key/",
        "https://rabbitrdp.ru/download/RabbitRDP.zip");

    [Fact]
    public void Text_body_contains_the_key_edition_and_links()
    {
        var text = KeyMailTemplates.Text(Message);

        Assert.Contains(Message.Key, text);
        Assert.Contains("VIP", text);
        Assert.Contains("https://lic.rabbitrdp.ru/key/", text);
        Assert.Contains("https://rabbitrdp.ru/download/RabbitRDP.zip", text);
    }

    [Fact]
    public void Subject_names_the_edition()
    {
        Assert.Equal("Ваш ключ RabbitRDP VIP", KeyMailTemplates.Subject(Message));
    }

    [Fact]
    public void Html_body_escapes_the_key()
    {
        var dangerous = Message with { Key = "<script>alert(1)</script>" };

        var html = KeyMailTemplates.Html(dangerous);

        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("<script>alert", html);
    }

    [Fact]
    public void Template_does_not_leak_secrets()
    {
        var text = KeyMailTemplates.Text(Message) + KeyMailTemplates.Html(Message);

        Assert.DoesNotContain("SUPERRDP", text);
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
    }
}
