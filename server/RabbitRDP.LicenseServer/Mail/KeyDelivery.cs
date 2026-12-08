using RabbitRDP.LicenseServer.Data;

namespace RabbitRDP.LicenseServer.Mail;

/// <summary>Builds and sends the key email, recording the outcome in the audit log.</summary>
public static class KeyDelivery
{
    public static KeyMailMessage Message(DonationRecord record, LicenseServerOptions options) => new(
        record.Email,
        record.LicenseKey ?? "",
        record.Edition,
        record.CreatedAt,
        $"{options.PublicBaseUrl.TrimEnd('/')}/key/",
        $"{options.SiteUrl.TrimEnd('/')}/download/RabbitRDP.zip");

    public static async Task DeliverAsync(DonationRecord record, LicenseRepository repository,
        IKeyMailer mailer, LicenseServerOptions options, long now, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(record.LicenseKey))
            return;

        if (string.IsNullOrWhiteSpace(record.Email))
        {
            repository.Audit(record.Id, "email-skipped", "no-email", now);
            return;
        }

        if (!mailer.IsConfigured)
        {
            repository.Audit(record.Id, "email-skipped", "smtp-not-configured", now);
            return;
        }

        try
        {
            await mailer.SendKeyAsync(Message(record, options));
        }
        catch (Exception exception)
        {
            logger?.LogWarning(exception, "Failed to email a key for donation {DonationId}", record.Id);
            repository.Audit(record.Id, "email-failed", exception.GetType().Name, now);
            return;
        }

        repository.SetEmailedAt(record.Id, now);
        repository.Audit(record.Id, "email-sent", Mask(record.Email), now);
    }

    /// <summary>Keeps the audit log useful without duplicating the full address.</summary>
    public static string Mask(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
            return "";
        var at = email.IndexOf('@');
        if (at <= 0)
            return "***";
        return $"{email[0]}***{email[at..]}";
    }
}
