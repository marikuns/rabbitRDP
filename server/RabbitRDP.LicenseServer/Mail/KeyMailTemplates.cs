using System.Globalization;
using System.Net;
using System.Text;

namespace RabbitRDP.LicenseServer.Mail;

/// <summary>Russian plain-text and HTML bodies for the key email.</summary>
public static class KeyMailTemplates
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    public static string EditionLabel(string edition) => edition switch
    {
        "vip" => "VIP",
        "pro" => "Pro",
        _ => "Pro",
    };

    public static string Subject(KeyMailMessage message) =>
        $"Ваш ключ RabbitRDP {EditionLabel(message.Edition)}";

    public static string Text(KeyMailMessage message)
    {
        var date = FormatDate(message.CreatedAt);
        return $"""
            Спасибо за поддержку RabbitRDP!

            Ваш ключ {EditionLabel(message.Edition)} ({date}):

            {message.Key}

            Как применить: откройте приложение, раздел «Лицензия», вставьте ключ в поле и нажмите «Применить».
            Ключ бессрочный, работает офлайн и не привязан к компьютеру.

            Ключ всегда можно посмотреть здесь: {message.KeyPageUrl}
            Скачать RabbitRDP: {message.DownloadUrl}

            Если ключ не подходит, ответьте на это письмо.
            """;
    }

    public static string Html(KeyMailMessage message)
    {
        var date = WebUtility.HtmlEncode(FormatDate(message.CreatedAt));
        var edition = EditionLabel(message.Edition);
        var key = WebUtility.HtmlEncode(message.Key);
        var keyPage = WebUtility.HtmlEncode(message.KeyPageUrl);
        var download = WebUtility.HtmlEncode(message.DownloadUrl);

        return $"""
            <!DOCTYPE html>
            <html lang="ru">
            <head><meta charset="utf-8" /><title>Ключ RabbitRDP</title></head>
            <body style="margin:0;padding:24px;background:#0f1115;font-family:Segoe UI,Roboto,Arial,sans-serif;color:#e6e8ee;">
              <div style="max-width:560px;margin:0 auto;background:#171a21;border:1px solid #2a2f3a;border-radius:14px;padding:24px;">
                <h1 style="margin:0 0 8px;font-size:20px;color:#ffffff;">Спасибо за поддержку RabbitRDP</h1>
                <p style="margin:0 0 20px;color:#9aa3b2;">Ваш ключ {edition} от {date}.</p>
                <div style="background:#0f1115;border:1px solid #2a2f3a;border-radius:10px;padding:14px;margin-bottom:20px;">
                  <code style="font-family:Consolas,Menlo,monospace;font-size:15px;color:#8fd3ff;word-break:break-all;">{key}</code>
                </div>
                <p style="margin:0 0 12px;line-height:1.5;">Откройте приложение, раздел «Лицензия», вставьте ключ и нажмите «Применить». Ключ бессрочный, работает офлайн и не привязан к компьютеру.</p>
                <p style="margin:0 0 12px;line-height:1.5;">
                  <a href="{keyPage}" style="color:#8fd3ff;">Страница получения ключа</a> ·
                  <a href="{download}" style="color:#8fd3ff;">Скачать RabbitRDP</a>
                </p>
                <p style="margin:16px 0 0;color:#6f7887;font-size:12px;">Если ключ не подходит, ответьте на это письмо.</p>
              </div>
            </body>
            </html>
            """;
    }

    private static string FormatDate(long unixSeconds) =>
        DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime()
            .ToString("d MMMM yyyy, HH:mm", Ru);
}

/// <summary>Delivers keys through an SMTP relay; registered only when SMTP is configured.</summary>
public sealed class SmtpKeyMailer : IKeyMailer
{
    private readonly SmtpOptions _options;

    public SmtpKeyMailer(SmtpOptions options) => _options = options;

    public bool IsConfigured => _options.IsConfigured;

    public async Task SendKeyAsync(KeyMailMessage message, CancellationToken cancellationToken = default)
    {
        using var mail = new System.Net.Mail.MailMessage
        {
            From = new System.Net.Mail.MailAddress(_options.From, _options.FromName, Encoding.UTF8),
            Subject = KeyMailTemplates.Subject(message),
            SubjectEncoding = Encoding.UTF8,
            BodyEncoding = Encoding.UTF8,
            IsBodyHtml = false,
            Body = KeyMailTemplates.Text(message),
        };
        mail.To.Add(new System.Net.Mail.MailAddress(message.To));

        using var html = System.Net.Mail.AlternateView.CreateAlternateViewFromString(
            KeyMailTemplates.Html(message), Encoding.UTF8, "text/html");
        mail.AlternateViews.Add(html);

        using var client = new System.Net.Mail.SmtpClient(_options.Host, _options.Port)
        {
            EnableSsl = _options.EnableSsl,
            DeliveryMethod = System.Net.Mail.SmtpDeliveryMethod.Network,
            Timeout = 20000,
        };
        if (!string.IsNullOrWhiteSpace(_options.User))
            client.Credentials = new NetworkCredential(_options.User, _options.Password);

        await client.SendMailAsync(mail, cancellationToken);
    }
}
