using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using MilsimPlanning.Api.Email;

namespace MilsimPlanning.Api.Tests.Fixtures;

public sealed class FakeEmail : IEmailService
{
    public ConcurrentQueue<OutgoingEmail> Sent { get; } = new();
    public bool Fail;

    /// <summary>Addresses the mail service refuses in a batch (lower case). Lets a test lose ONE recipient and keep the rest.</summary>
    public HashSet<string> FailTo { get; } = [];

    public Task SendAsync(OutgoingEmail email, CancellationToken ct = default)
    {
        if (Fail) throw new EmailSendException("fail for the test", new Exception("smtp"));
        Sent.Enqueue(email);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Everything succeeds here. The retry, the chunking and the per-recipient result belong to the
    /// real sender and are tested against a fake Resend ENDPOINT (ResendRetryTests) -- faking the
    /// service, as this does, would skip the thing under test.
    /// </summary>
    public async Task<EmailBatchResult> SendBatchAsync(IReadOnlyList<OutgoingEmail> emails, CancellationToken ct = default)
    {
        var outcomes = new List<EmailOutcome>();
        foreach (var e in emails)
        {
            if (FailTo.Contains(e.To.ToLowerInvariant())) { outcomes.Add(new EmailOutcome(e.To, false, "refused for the test")); continue; }
            await SendAsync(e, ct);
            outcomes.Add(new EmailOutcome(e.To, true, null));
        }
        return new EmailBatchResult(outcomes);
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
