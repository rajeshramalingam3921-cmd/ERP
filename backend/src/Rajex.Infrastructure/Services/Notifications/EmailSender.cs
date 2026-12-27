using System.Net;
using System.Net.Mail;

namespace Rajex.Infrastructure.Services.Notifications;

public record EmailAttachment(string FileName, string ContentType, byte[] Content);
public record OutgoingEmail(string To, string Subject, string Body, EmailAttachment? Attachment = null);

/// <summary>
/// The e-mail channel. The default <see cref="UnconfiguredEmailSender"/> sends nothing and says so; nothing is queued while
/// no provider is configured, and no delivery is ever reported that did not happen.
/// </summary>
public interface IEmailSender
{
    /// <summary>Short provider name shown to users, e.g. "SMTP (smtp.example.com)".</summary>
    string Name { get; }
    bool IsConfigured { get; }
    Task SendAsync(OutgoingEmail message, CancellationToken ct);
}

public sealed class EmailNotConfiguredException() : Exception("No e-mail provider is configured on this server.");

public sealed class UnconfiguredEmailSender : IEmailSender
{
    public string Name => "Not configured";
    public bool IsConfigured => false;
    public Task SendAsync(OutgoingEmail message, CancellationToken ct) => throw new EmailNotConfiguredException();
}

/// <summary>Settings under <c>Email:Smtp</c>. The password comes from an environment variable or secret store, never from source control.</summary>
public sealed class SmtpOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    /// <summary>STARTTLS. Leave on for any real server.</summary>
    public bool EnableSsl { get; set; } = true;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? From { get; set; }
    public string? FromName { get; set; }
    public int TimeoutSeconds { get; set; } = 30;

    public bool IsSet => !string.IsNullOrWhiteSpace(Host);

    public void Validate()
    {
        if (!IsSet) return;
        if (string.IsNullOrWhiteSpace(From) || !MailAddress.TryCreate(From, out _))
            throw new InvalidOperationException("Email:Smtp:From must be a valid address when Email:Smtp:Host is set.");
        if (Port is < 1 or > 65535) throw new InvalidOperationException("Email:Smtp:Port is out of range.");
        // There the server expects TLS from the first byte, which SmtpClient cannot: both would wait for each other.
        if (Port == 465) throw new InvalidOperationException("Email:Smtp:Port 465 is not supported. Use the provider's port with STARTTLS, usually 587.");
        if (string.IsNullOrEmpty(Username) != string.IsNullOrEmpty(Password))
            throw new InvalidOperationException("Set both Email:Smtp:Username and Email:Smtp:Password, or neither.");
    }
}

/// <summary>Plain SMTP submission (System.Net.Mail). Works with any provider that offers SMTP relay with STARTTLS.</summary>
public sealed class SmtpEmailSender(SmtpOptions options) : IEmailSender
{
    public string Name => $"SMTP ({options.Host})";
    public bool IsConfigured => true;

    public async Task SendAsync(OutgoingEmail message, CancellationToken ct)
    {
        using var client = new SmtpClient(options.Host!, options.Port)
        {
            EnableSsl = options.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            UseDefaultCredentials = false,
        };
        if (!string.IsNullOrEmpty(options.Username)) client.Credentials = new NetworkCredential(options.Username, options.Password);
        using var mail = new MailMessage
        {
            From = new MailAddress(options.From!, options.FromName ?? "Vornlo"),
            Subject = message.Subject,
            Body = message.Body,
            IsBodyHtml = false,
            BodyEncoding = System.Text.Encoding.UTF8,
            SubjectEncoding = System.Text.Encoding.UTF8,
        };
        mail.To.Add(new MailAddress(message.To));
        if (message.Attachment is { } a)
            mail.Attachments.Add(new Attachment(new MemoryStream(a.Content), a.FileName, a.ContentType));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);      // SmtpClient.Timeout is for Send only
        limit.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
        try { await client.SendMailAsync(mail, limit.Token); }
        catch (Exception) when (limit.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new TimeoutException($"The mail server {options.Host}:{options.Port} did not answer within {options.TimeoutSeconds} seconds.");
        }
    }
}
