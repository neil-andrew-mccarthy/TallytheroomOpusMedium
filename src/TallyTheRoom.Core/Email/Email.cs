using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using TallyTheRoom.Core.Data;

namespace TallyTheRoom.Core.Email;

public interface IEmailSender
{
    Task SendAsync(string to, string subject, string html, CancellationToken ct);
}

/// <summary>Mailpit locally. Any SMTP provider, including Resend, when live.</summary>
public class SmtpOptions
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 1025;
    public string? Username { get; set; }
    public string? Password { get; set; }
    /// <summary>Must stay true everywhere except local Mailpit, which has no TLS.</summary>
    public bool RequireTls { get; set; } = true;
    public string FromEmail { get; set; } = "hello@tallytheroom.local";
    public string FromName { get; set; } = "TallyTheRoom";
}

public class SmtpEmailSender(IOptions<SmtpOptions> options) : IEmailSender
{
    public async Task SendAsync(string to, string subject, string html, CancellationToken ct)
    {
        var o = options.Value;
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(o.FromName, o.FromEmail));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Body = new BodyBuilder { HtmlBody = html }.ToMessageBody();

        using var client = new SmtpClient { Timeout = 15_000 };
        var security = !o.RequireTls ? SecureSocketOptions.None
            : o.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        await client.ConnectAsync(o.Host, o.Port, security, ct);
        if (!string.IsNullOrEmpty(o.Username)) await client.AuthenticateAsync(o.Username, o.Password ?? "", ct);
        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
    }
}

public class OutboxProcessor(AppDbContext db, IEmailSender sender, ILogger<OutboxProcessor> log)
{
    public const int MaxAttempts = 6;

    /// <summary>
    /// Sends one due email. Returns false when none are due. The row stays locked while it is
    /// sent, so several workers can run at once without sending the same email twice.
    /// </summary>
    public async Task<bool> ProcessNextAsync(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var email = (await db.OutboxEmails.FromSql($"""
            SELECT * FROM outbox_emails
            WHERE sent_at IS NULL AND failed_at IS NULL AND next_attempt_at <= {now}
            ORDER BY next_attempt_at LIMIT 1 FOR UPDATE SKIP LOCKED
            """).ToListAsync(ct)).SingleOrDefault();
        if (email is null) return false;

        email.Attempts++;
        try
        {
            await sender.SendAsync(email.ToEmail, email.Subject, email.BodyHtml, ct);
            email.SentAt = DateTimeOffset.UtcNow;
            email.LastError = null;
            email.BodyHtml = "";
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            email.LastError = ex.Message;
            if (email.Attempts >= MaxAttempts)
            {
                email.FailedAt = DateTimeOffset.UtcNow;
                email.BodyHtml = "";
                log.LogError(ex, "Gave up on email {EmailId} after {Attempts} attempts", email.Id, email.Attempts);
            }
            else
            {
                email.NextAttemptAt = DateTimeOffset.UtcNow.AddSeconds(15 * Math.Pow(2, email.Attempts - 1));
                log.LogWarning(ex, "Email {EmailId} failed, attempt {Attempts}", email.Id, email.Attempts);
            }
        }

        // Once sent, record it even if the worker is shutting down, or it would be sent again.
        await db.SaveChangesAsync(CancellationToken.None);
        await tx.CommitAsync(CancellationToken.None);
        db.ChangeTracker.Clear();
        return true;
    }
}
