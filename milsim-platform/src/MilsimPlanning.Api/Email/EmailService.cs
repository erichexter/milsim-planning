using System.Collections.Concurrent;
using Resend;

namespace MilsimPlanning.Api.Email;

/// <summary>One outgoing email. <see cref="Html"/> must already be encoded; build it with <see cref="EmailHtml"/>.</summary>
public sealed record OutgoingEmail(string To, string Subject, string Html, string Text);

public interface IEmailService
{
    Task SendAsync(OutgoingEmail email, CancellationToken ct = default);

    /// <summary>Sends in batches of 100 (Resend's batch limit). Returns how many were accepted.</summary>
    Task<int> SendBatchAsync(IReadOnlyList<OutgoingEmail> emails, CancellationToken ct = default);
}

/// <summary>
/// Real email through Resend (BUILD-PLAN 2.1: the same account and sending domain Tracking uses). This
/// replaces the old stub that only wrote a log line, so invites and resets had never been sent.
/// Failures throw <see cref="EmailSendException"/>; callers decide whether to retry or report.
/// </summary>
public sealed class ResendEmailService(IResend resend, IConfiguration config, ILogger<ResendEmailService> log) : IEmailService
{
    public const int BatchSize = 100;

    private string From => config["Email:From"] ?? throw new InvalidOperationException("Email:From is not set.");

    public async Task SendAsync(OutgoingEmail email, CancellationToken ct = default)
    {
        try
        {
            await resend.EmailSendAsync(ToMessage(email), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The address is personal data; log only its domain.
            log.LogError(ex, "Email send failed (to domain {Domain})", DomainOf(email.To));
            throw new EmailSendException("The email could not be sent.", ex);
        }
    }

    public async Task<int> SendBatchAsync(IReadOnlyList<OutgoingEmail> emails, CancellationToken ct = default)
    {
        int sent = 0;
        foreach (OutgoingEmail[] chunk in emails.Chunk(BatchSize))
        {
            try
            {
                await resend.EmailBatchAsync(chunk.Select(ToMessage).ToList(), ct);
                sent += chunk.Length;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Email batch of {Count} failed", chunk.Length);
                throw new EmailSendException($"{sent} of {emails.Count} emails were sent before a failure.", ex);
            }
        }
        return sent;
    }

    private EmailMessage ToMessage(OutgoingEmail e)
    {
        var m = new EmailMessage { From = From, Subject = e.Subject, HtmlBody = e.Html, TextBody = e.Text };
        m.To.Add(e.To);
        return m;
    }

    internal static string DomainOf(string address) => address.Contains('@') ? address[(address.IndexOf('@') + 1)..] : "?";
}

public sealed class EmailSendException(string message, Exception inner) : Exception(message, inner);

/// <summary>
/// Development only: keeps emails in memory instead of sending them, so a local run and the Playwright
/// smoke test can read a confirmation code. Never registered outside Development (see Program.cs).
/// </summary>
public sealed class DevOutboxEmailService(ILogger<DevOutboxEmailService> log) : IEmailService
{
    private static readonly ConcurrentQueue<(DateTimeOffset At, OutgoingEmail Email)> Box = new();

    public static IReadOnlyList<(DateTimeOffset At, OutgoingEmail Email)> Messages => Box.ToArray();

    public Task SendAsync(OutgoingEmail email, CancellationToken ct = default)
    {
        Box.Enqueue((DateTimeOffset.UtcNow, email));
        while (Box.Count > 200) Box.TryDequeue(out _);
        log.LogInformation("Dev outbox: {Subject} (to domain {Domain})", email.Subject, ResendEmailService.DomainOf(email.To));
        return Task.CompletedTask;
    }

    public async Task<int> SendBatchAsync(IReadOnlyList<OutgoingEmail> emails, CancellationToken ct = default)
    {
        foreach (OutgoingEmail e in emails) await SendAsync(e, ct);
        return emails.Count;
    }
}
