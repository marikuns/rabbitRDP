namespace RabbitRDP.LicenseServer.Mail;

/// <summary>A key ready to be delivered by email.</summary>
public sealed record KeyMailMessage(
    string To,
    string Key,
    string Edition,
    long CreatedAt,
    string KeyPageUrl,
    string DownloadUrl);

public interface IKeyMailer
{
    /// <summary>False when SMTP is not configured; nothing is sent in that case.</summary>
    bool IsConfigured { get; }

    Task SendKeyAsync(KeyMailMessage message, CancellationToken cancellationToken = default);
}

/// <summary>Used when SMTP is not configured: keeps the key in the admin panel only.</summary>
public sealed class NullKeyMailer : IKeyMailer
{
    public bool IsConfigured => false;

    public Task SendKeyAsync(KeyMailMessage message, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
