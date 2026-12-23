using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TallyTheRoom.Core.Email;
using TallyTheRoom.Core.Entities;

namespace TallyTheRoom.Tests;

[Collection("app")]
public class OutboxTests(AppFixture app)
{
    private sealed class FakeSender(string? failFor = null) : IEmailSender
    {
        public ConcurrentBag<string> Sent { get; } = [];
        public async Task SendAsync(string to, string subject, string html, CancellationToken ct)
        {
            await Task.Delay(20, ct);
            if (to == failFor) throw new IOException("mail server down");
            Sent.Add(to);
        }
    }

    private Task<bool> Drain(IEmailSender sender) => app.WithDbAsync(async db =>
    {
        var processor = new OutboxProcessor(db, sender, NullLogger<OutboxProcessor>.Instance);
        while (await processor.ProcessNextAsync(default)) { }
        return true;
    });

    private Task<int> Queue(params string[] to) => app.WithDbAsync(db =>
    {
        db.OutboxEmails.AddRange(to.Select(t => new OutboxEmail { ToEmail = t, Subject = "Hi", BodyHtml = "secret link" }));
        return db.SaveChangesAsync();
    });

    [Fact]
    public async Task Concurrent_workers_send_each_email_once()
    {
        var emails = Enumerable.Range(0, 12).Select(_ => AppFixture.Email()).ToArray();
        await Queue(emails);
        var sender = new FakeSender();
        await Task.WhenAll(Drain(sender), Drain(sender), Drain(sender));
        Assert.Equal(emails.Order(), sender.Sent.Where(emails.Contains).Order());
    }

    [Fact]
    public async Task A_failed_email_is_kept_for_retry_and_a_sent_one_drops_its_link()
    {
        var (bad, good) = (AppFixture.Email(), AppFixture.Email());
        await Queue(bad, good);
        await Drain(new FakeSender(failFor: bad));
        var rows = await app.WithDbAsync(db => db.OutboxEmails.Where(e => e.ToEmail == bad || e.ToEmail == good)
            .ToDictionaryAsync(e => e.ToEmail));
        Assert.Null(rows[bad].SentAt);
        Assert.Equal(1, rows[bad].Attempts);
        Assert.True(rows[bad].NextAttemptAt > DateTimeOffset.UtcNow);
        Assert.Equal("secret link", rows[bad].BodyHtml);
        Assert.NotNull(rows[good].SentAt);
        Assert.Equal("", rows[good].BodyHtml);
    }
}
