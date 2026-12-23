using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using TallyTheRoom.Core.Data;
using TallyTheRoom.Core.Entities;

namespace TallyTheRoom.Api.Auth;

/// <summary>Single-use links. Only the hash is stored, so a database leak does not expose them.</summary>
public static class Tokens
{
    public static string Create() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

public class AccountEmails(AppDbContext db, IConfiguration config)
{
    private string Url(string path) =>
        (config["App:BaseUrl"] ?? throw new InvalidOperationException("Set App__BaseUrl.")).TrimEnd('/') + path;

    public void QueueInvite(string to, string orgName, string token) => Queue(to,
        $"Join {orgName} on TallyTheRoom",
        $"You have been invited to join {orgName} on TallyTheRoom.",
        "Accept invitation", Url($"/accept-invite#{token}"), "This link works for 7 days.");

    public void QueueReset(string to, string token) => Queue(to,
        "Reset your TallyTheRoom password",
        "Use the button below to choose a new password.",
        "Choose a new password", Url($"/reset-password#{token}"),
        "This link works for 1 hour. If you did not ask for it, you can ignore this email.");

    private void Queue(string to, string subject, string intro, string button, string url, string note) =>
        db.OutboxEmails.Add(new OutboxEmail
        {
            ToEmail = to,
            Subject = subject,
            BodyHtml = $"""
                <div style="font-family:Inter,Arial,sans-serif;color:#0F172A;max-width:480px;margin:0 auto;padding:24px">
                  <p>{WebUtility.HtmlEncode(intro)}</p>
                  <p><a href="{WebUtility.HtmlEncode(url)}" style="display:inline-block;background:#047857;color:#ffffff;padding:12px 20px;border-radius:8px;text-decoration:none;font-weight:600">{WebUtility.HtmlEncode(button)}</a></p>
                  <p style="color:#64748B;font-size:14px">{WebUtility.HtmlEncode(note)}</p>
                </div>
                """,
        });
}
