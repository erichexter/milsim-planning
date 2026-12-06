using System.Net;
using System.Text;

namespace MilsimPlanning.Api.Tests.Fixtures;

/// <summary>
/// A fake Resend HTTP endpoint (#975).
///
/// WHY AT THE HTTP LEVEL. The other tests fake <c>IEmailService</c>, which is the right thing when a
/// test cares that an email was queued. It is the wrong thing here: faking the service skips the
/// thing under test. Batching, the retry, and the decision about which failures are worth retrying
/// all live inside <c>ResendEmailService</c> and the Resend client, and a fake service replaces both.
///
/// So this replaces only the transport. The real <c>ResendEmailService</c> and the real client run,
/// and what they get back is whatever the test queued.
///
/// <see cref="Replies"/> is a queue: each request takes the next one, and the last reply repeats once
/// the queue runs dry. That is what lets a test say "fail twice with 500, then succeed" and have the
/// retry do the rest.
/// </summary>
public sealed class FakeResendEndpoint : HttpMessageHandler
{
    private readonly Queue<HttpStatusCode> _replies = new();
    private HttpStatusCode _last = HttpStatusCode.OK;

    /// <summary>Every request this endpoint received, in order, with its body.</summary>
    public List<string> Requests { get; } = [];

    /// <summary>
    /// The Idempotency-Key header on each request, in order. A retry that carries a DIFFERENT key is
    /// a second send as far as Resend is concerned, so this is what a double-send test looks at.
    /// </summary>
    public List<string?> IdempotencyKeys { get; } = [];

    /// <summary>Statuses that should be delivered as a transport failure rather than a response.</summary>
    private readonly HashSet<HttpStatusCode> _throwAsTimeout = [];

    /// <summary>
    /// Makes the NEXT reply of this status arrive as a timeout instead: the request is still counted
    /// and its key recorded, which is the accept-then-lose-the-answer case.
    /// </summary>
    public FakeResendEndpoint TimeOutOn(HttpStatusCode status)
    {
        _throwAsTimeout.Add(status);
        return this;
    }

    public int CallCount => Requests.Count;

    /// <summary>Queue the statuses the endpoint will answer with, in order.</summary>
    public FakeResendEndpoint Replies(params HttpStatusCode[] statuses)
    {
        foreach (HttpStatusCode s in statuses) _replies.Enqueue(s);
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
        IdempotencyKeys.Add(request.Headers.TryGetValues("Idempotency-Key", out var keys)
            ? keys.FirstOrDefault() : null);

        HttpStatusCode status = _replies.Count > 0 ? _replies.Dequeue() : _last;
        _last = status;

        /* The dangerous case: Resend ACCEPTED the batch and the answer never arrived. The request is
         * already counted above, which is the point -- the send happened. */
        if (_throwAsTimeout.Remove(status))
            throw new TaskCanceledException("the answer never arrived", new TimeoutException());

        /* Resend answers JSON either way, and the ERROR SHAPE MATTERS. The client parses the body to
         * decide what kind of failure this is; my first version put "name":"fake" in it, which the
         * client could not deserialize, so it produced a non-transient exception for a 502 and the
         * retry never fired. A fake that answers in a shape the real client cannot read is a fake
         * that tests the wrong thing.
         *
         * These are Resend's own names. */
        string name = (int)status switch
        {
            429 => "rate_limit_exceeded",
            >= 500 => "internal_server_error",
            _ => "validation_error",
        };
        string body = status == HttpStatusCode.OK
            ? """{"data":[{"id":"00000000-0000-0000-0000-000000000001"}]}"""
            : $$"""{"statusCode":{{(int)status}},"name":"{{name}}","message":"fake endpoint said {{(int)status}}"}""";

        return new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
    }
}
