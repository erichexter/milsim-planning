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

    /// <summary>The 6-digit code in the newest email to <paramref name="to"/>.</summary>
    public string LastCodeFor(string to)
    {
        OutgoingEmail mail = Sent.Reverse().First(m => m.To == to);
        Match m = Regex.Match(mail.Text, @"(\d{3}) (\d{3})");
        return m.Groups[1].Value + m.Groups[2].Value;
    }
}
