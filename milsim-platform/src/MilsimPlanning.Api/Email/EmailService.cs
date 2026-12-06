using System.Collections.Concurrent;
using Resend;

namespace MilsimPlanning.Api.Email;

/// <summary>One outgoing email. <see cref="Html"/> must already be encoded; build it with <see cref="EmailHtml"/>.</summary>
public sealed record OutgoingEmail(string To, string Subject, string Html, string Text);

/// <summary>
/// What happened to each recipient of a batch (#975). Resend accepts a CHUNK at a time, so the
/// outcome is known per chunk; every address in an accepted chunk is Sent, every address in a
/// refused one is Failed with the reason. Saying so per address is what lets a leader ask "did this
/// person get it" and an admin ask "which ones failed".
/// </summary>
public sealed record EmailBatchResult(IReadOnlyList<EmailOutcome> Outcomes)
{
    public int Sent => Outcomes.Count(o => o.Ok);
    public int Failed => Outcomes.Count(o => !o.Ok);
}

public sealed record EmailOutcome(string To, bool Ok, string? Error);

public interface IEmailService
{
    Task SendAsync(OutgoingEmail email, CancellationToken ct = default);

    /// <summary>Sends in batches of 100 (Resend's batch limit). Returns how many were accepted.</summary>
    /// <summary>
    /// Sends in chunks and reports what happened to EVERY recipient. It does not throw on a failed
    /// chunk: a blast to ninety-seven people where one chunk is refused has still reached the other
    /// recipients, and the caller needs to record that rather than lose it to an exception.
    /// </summary>
    Task<EmailBatchResult> SendBatchAsync(IReadOnlyList<OutgoingEmail> emails, CancellationToken ct = default);
}

/// <summary>
/// Real email through Resend (BUILD-PLAN 2.1: the same account and sending domain Tracking uses). This
/// replaces the old stub that only wrote a log line, so invites and resets had never been sent.
/// Failures throw <see cref="EmailSendException"/>; callers decide whether to retry or report.
///
/// ## Retry (#975)
///
/// A chunk that fails for a TRANSIENT reason is retried with exponential backoff. Whether a failure
/// is transient is <see cref="ResendException.IsTransient"/>'s answer, not ours: the client already
/// knows which status codes mean "try again" and re-deciding that here would be a second copy of
/// somebody else's rules, wrong the first time their API changes.
///
/// A permanent failure — a malformed address, a rejected domain — is NOT retried. Retrying it three
/// times only delays the error and sends the same bad request twice more.
///
/// The wait comes from <see cref="TimeProvider"/>, so tests exercise the backoff without sleeping.
/// </summary>
public sealed class ResendEmailService(
    IResend resend, IConfiguration config, ILogger<ResendEmailService> log, TimeProvider clock) : IEmailService
{
    public const int BatchSize = 100;

    /// <summary>One try plus three retries. Four attempts over about seven seconds.</summary>
    public const int MaxAttempts = 4;

    /// <summary>1s, 2s, 4s. Doubling, so a provider having a bad minute is not hammered.</summary>
    internal static TimeSpan Backoff(int attempt) => TimeSpan.FromSeconds(Math.Pow(2, attempt - 1));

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

    public async Task<EmailBatchResult> SendBatchAsync(
        IReadOnlyList<OutgoingEmail> emails, CancellationToken ct = default)
    {
        var outcomes = new List<EmailOutcome>(emails.Count);
        int sent = 0;

        foreach (OutgoingEmail[] chunk in emails.Chunk(BatchSize))
        {
            try
            {
                await SendChunkWithRetryAsync(chunk, sent, emails.Count, ct);
                sent += chunk.Length;
                foreach (OutgoingEmail e in chunk) outcomes.Add(new EmailOutcome(e.To, true, null));
            }
            catch (EmailSendException ex)
            {
                /* The chunk is lost, the ones before it are not. Carrying on means a blast where one
                 * chunk is refused still reaches everybody else, and -- more to the point -- the
                 * caller is told exactly who missed out instead of inheriting an exception and a
                 * count that stops short. */
                string reason = ex.InnerException?.Message ?? ex.Message;
                foreach (OutgoingEmail e in chunk) outcomes.Add(new EmailOutcome(e.To, false, reason));
            }
        }

        return new EmailBatchResult(outcomes);
    }

    /// <summary>
    /// One chunk, retried while the failure is transient. The caller's <paramref name="alreadySent"/>
    /// goes into the exception message so a partial send says how far it got.
    /// </summary>
    private async Task SendChunkWithRetryAsync(
        OutgoingEmail[] chunk, int alreadySent, int total, CancellationToken ct)
    {
        /* ONE KEY PER CHUNK, THE SAME ON EVERY ATTEMPT (Wolf, review of #1114).
         *
         * A retry is only safe if a failure means "not sent". It does not. Resend can accept a batch
         * and then the answer can be lost -- a timeout, a 502 from something in front of it -- and my
         * first version sent the whole chunk again. A hundred people get the announcement twice, and
         * the only sign is the complaints.
         *
         * The key is generated once, outside the attempt loop, so every attempt carries the same one
         * and Resend answers the second with what it did the first time. Generated per chunk rather
         * than per blast, because a blast is several independent requests and sharing one key across
         * them would make the second chunk look like a repeat of the first. */
        string idempotencyKey = Guid.NewGuid().ToString("N");

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await resend.EmailBatchAsync(idempotencyKey, chunk.Select(ToMessage).ToList(), ct);
                if (attempt > 1)
                    log.LogInformation("Email batch of {Count} sent on attempt {Attempt}", chunk.Length, attempt);
                return;
            }
            /* ONLY the caller's cancellation. HttpClient reports its OWN timeout as a
             * TaskCanceledException, which derives from this — so catching the type alone treats a
             * lost answer as "the caller asked us to stop" and never retries it. That is precisely
             * the accept-then-timeout case, and it slipped through until a test went looking for it.
             *
             * The token is what tells them apart: if nobody asked us to stop, this is the transport. */
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                /* Whether this is worth retrying is the CLIENT's answer, not ours. Re-deciding which
                 * status codes mean "try again" here would be a second copy of somebody else's
                 * rules, wrong the first time their API changes. */
                bool transient = IsWorthRetrying(ex);
                bool lastAttempt = attempt >= MaxAttempts;

                if (!transient || lastAttempt)
                {
                    log.LogError(ex, "Email batch of {Count} failed on attempt {Attempt} ({Kind})",
                        chunk.Length, attempt, transient ? "transient, out of attempts" : "permanent");
                    throw new EmailSendException(
                        $"{alreadySent} of {total} emails were sent before a failure.", ex);
                }

                TimeSpan wait = Backoff(attempt);
                log.LogWarning(ex, "Email batch of {Count} failed on attempt {Attempt}; retrying in {Seconds}s",
                    chunk.Length, attempt, wait.TotalSeconds);
                await Task.Delay(wait, clock, ct);
            }
        }
    }

    /// <summary>
    /// Whether a failure is worth another attempt.
    ///
    /// The client's own <see cref="ResendException.IsTransient"/> is the first answer, because it
    /// knows its API and re-deciding that here would be a second copy of somebody else's rules.
    ///
    /// But it is not the ONLY answer, and a test found why: when the error body cannot be parsed —
    /// a proxy returning an HTML page on a 502, say — the client has nothing to classify and reports
    /// not-transient. A gateway error with an unreadable body is exactly the case retrying exists
    /// for, so the status code is consulted as well: 408, 429 and 5xx are worth another go whatever
    /// the body said.
    /// </summary>
    internal static bool IsWorthRetrying(Exception ex) => ex switch
    {
        ResendException { IsTransient: true } => true,
        /* StatusCode is NULLABLE on a ResendException: the client leaves it unset when the failure
         * happened before a response (a DNS failure, a dropped connection). Casting it blind throws
         * inside the retry decision, which turns a retryable network blip into an unhandled error.
         *
         * No status means no response arrived, so it is worth retrying -- the same reading as
         * HttpRequestException below. Pre-existing; found by building --no-incremental (#1000). */
        ResendException { StatusCode: null } => true,
        ResendException r => (int)r.StatusCode! is 408 or 429 or >= 500,
        HttpRequestException => true,   // the connection itself failed
        TimeoutException => true,
        /* HttpClient's own timeout. By the time it fires, the request may already have been
         * ACCEPTED — which is why every attempt carries the same idempotency key. */
        TaskCanceledException => true,
        _ => false,
    };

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

    public async Task<EmailBatchResult> SendBatchAsync(IReadOnlyList<OutgoingEmail> emails, CancellationToken ct = default)
    {
        foreach (OutgoingEmail e in emails) await SendAsync(e, ct);
        return new EmailBatchResult(emails.Select(e => new EmailOutcome(e.To, true, null)).ToList());
    }
}
