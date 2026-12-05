using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using MilsimPlanning.Api.Email;

namespace MilsimPlanning.Api.Tests.Fixtures;

public sealed class FakeEmail : IEmailService
{
    public ConcurrentQueue<OutgoingEmail> Sent { get; } = new();
    public bool Fail;

    public Task SendAsync(OutgoingEmail email, CancellationToken ct = default)
    {
        if (Fail) throw new EmailSendException("fail for the test", new Exception("smtp"));
        Sent.Enqueue(email);
        return Task.CompletedTask;
    }

    public async Task<int> SendBatchAsync(IReadOnlyList<OutgoingEmail> emails, CancellationToken ct = default)
    {
        foreach (var e in emails) await SendAsync(e, ct);
        return emails.Count;
    }

    /// <summary>
    /// Waits for an email that the background worker sends (announcements, squad moves, decisions).
    /// Throws when none arrives within <paramref name="timeout"/> (default 10 s).
    /// </summary>
    public async Task<OutgoingEmail> WaitForAsync(Func<OutgoingEmail, bool> match, TimeSpan? timeout = null)
    {
        DateTime until = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (DateTime.UtcNow < until)
        {
            OutgoingEmail? found = Sent.FirstOrDefault(match);
            if (found is not null) return found;
            await Task.Delay(25);
        }
        throw new TimeoutException("The expected email was not sent.");
    }

    /// <summary>The 6-digit code in the newest email to <paramref name="to"/>.</summary>
    public string LastCodeFor(string to)
    {
        OutgoingEmail mail = Sent.Reverse().First(m => m.To == to);
        Match m = Regex.Match(mail.Text, @"(\d{3}) (\d{3})");
        return m.Groups[1].Value + m.Groups[2].Value;
    }
}
