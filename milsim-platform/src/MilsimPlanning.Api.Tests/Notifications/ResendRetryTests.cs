using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using MilsimPlanning.Api.Email;
using MilsimPlanning.Api.Tests.Fixtures;
using Resend;

namespace MilsimPlanning.Api.Tests.Notifications;

/// <summary>
/// The Resend sender against a fake endpoint (#975): batching, retry with backoff, and a per-recipient
/// result.
///
/// These build the service directly rather than going through the API host, because what is under
/// test is <c>ResendEmailService</c> and the Resend client — and the host replaces
/// <c>IEmailService</c> with a fake, which would skip both.
///
/// The clock is a <see cref="FakeTimeProvider"/>, so four attempts with exponential backoff take no
/// real time. A test that genuinely slept seven seconds would be deleted by the third person who ran
/// the suite.
/// </summary>
public class ResendRetryTests
{
    /// <summary>The client takes IOptionsSnapshot; there is nothing to reload in a test.</summary>
    private sealed class StaticSnapshot(ResendClientOptions value) : IOptionsSnapshot<ResendClientOptions>
    {
        public ResendClientOptions Value => value;
        public ResendClientOptions Get(string? name) => value;
    }

    private static (ResendEmailService Service, FakeResendEndpoint Endpoint, FakeTimeProvider Clock) Build(
        params HttpStatusCode[] replies)
    {
        var endpoint = new FakeResendEndpoint().Replies(replies);
        var http = new HttpClient(endpoint) { BaseAddress = new Uri("https://api.resend.invalid/") };
        // ResendClient wants a snapshot, not a plain IOptions.
        var snapshot = new StaticSnapshot(new ResendClientOptions { ApiToken = "re_test_not_used" });
        var client = new ResendClient(snapshot, http);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Email:From"] = "BLUFOR <t@example.invalid>" })
            .Build();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 7, 0, 0, TimeSpan.Zero));
        var service = new ResendEmailService(client, config, NullLogger<ResendEmailService>.Instance, clock);
        return (service, endpoint, clock);
    }

    private static OutgoingEmail[] Mails(int n) =>
        Enumerable.Range(1, n).Select(i => new OutgoingEmail($"p{i}@example.invalid", "Stand to", "<p>Brief</p>", "Brief"))
            .ToArray();

    /// <summary>
    /// A test that waits on real time is a test somebody deletes. The backoff is driven by the fake
    /// clock, so this advances it rather than sleeping.
    /// </summary>
    private static async Task<T> RunAdvancingAsync<T>(FakeTimeProvider clock, Task<T> work)
    {
        while (!work.IsCompleted)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(1);
        }
        return await work;
    }

    [Fact]
    public async Task A_transient_failure_is_retried_and_then_succeeds()
    {
        // Two bad gateways, then it works. Four attempts are allowed, so three are used.
        (ResendEmailService service, FakeResendEndpoint endpoint, FakeTimeProvider clock) =
            Build(HttpStatusCode.BadGateway, HttpStatusCode.BadGateway, HttpStatusCode.OK);

        EmailBatchResult result = await RunAdvancingAsync(clock, service.SendBatchAsync(Mails(3)));

        endpoint.CallCount.Should().Be(3, "two failures and the attempt that worked");
        result.Sent.Should().Be(3);
        result.Failed.Should().Be(0);
        result.Outcomes.Should().OnlyContain(o => o.Ok);
    }

    [Fact]
    public async Task A_permanent_failure_is_not_retried()
    {
        // 422 is the provider saying the request itself is wrong. Sending it again changes nothing
        // and only delays telling the caller.
        (ResendEmailService service, FakeResendEndpoint endpoint, FakeTimeProvider clock) =
            Build(HttpStatusCode.UnprocessableEntity);

        EmailBatchResult result = await RunAdvancingAsync(clock, service.SendBatchAsync(Mails(2)));

        endpoint.CallCount.Should().Be(1, "a permanent failure must not be sent again");
        result.Sent.Should().Be(0);
        result.Failed.Should().Be(2);
        result.Outcomes.Should().OnlyContain(o => !o.Ok && o.Error != null);
    }

    [Fact]
    public async Task A_transient_failure_gives_up_after_the_last_attempt()
    {
        (ResendEmailService service, FakeResendEndpoint endpoint, FakeTimeProvider clock) =
            Build(HttpStatusCode.ServiceUnavailable);   // the last reply repeats, so it always fails

        EmailBatchResult result = await RunAdvancingAsync(clock, service.SendBatchAsync(Mails(1)));

        endpoint.CallCount.Should().Be(ResendEmailService.MaxAttempts,
            "it should stop after the configured number of attempts rather than retry forever");
        result.Failed.Should().Be(1);
    }

    [Fact]
    public async Task The_backoff_doubles()
    {
        // The schedule is a decision worth pinning: a flat retry hammers a provider having a bad
        // minute, which is the thing that turns a blip into an outage for everyone on that account.
        ResendEmailService.Backoff(1).Should().Be(TimeSpan.FromSeconds(1));
        ResendEmailService.Backoff(2).Should().Be(TimeSpan.FromSeconds(2));
        ResendEmailService.Backoff(3).Should().Be(TimeSpan.FromSeconds(4));
        await Task.CompletedTask;
    }

    /// <summary>
    /// The case that was wrong before a test found it. When the error body cannot be parsed — a
    /// proxy answering a 502 with an HTML page, say — the client has nothing to classify and reports
    /// not-transient. That is exactly the failure retrying exists for, so the status code decides.
    /// </summary>
    [Fact]
    public void A_gateway_error_is_retried_even_when_its_body_cannot_be_read()
    {
        var unreadable502 = new ResendException(HttpStatusCode.BadGateway, ErrorType.InternalServerError, "Failed deserializing error response");
        var validation422 = new ResendException(HttpStatusCode.UnprocessableEntity, ErrorType.InternalServerError, "Failed deserializing error response");

        ResendEmailService.IsWorthRetrying(unreadable502).Should().BeTrue(
            "a gateway error is worth another go whatever its body said");
        ResendEmailService.IsWorthRetrying(validation422).Should().BeFalse(
            "an unreadable body must not turn a permanent refusal into an endless retry");
        ResendEmailService.IsWorthRetrying(new HttpRequestException("connection reset")).Should().BeTrue();
    }

    /// <summary>
    /// The case Wolf's review named, and the reason retrying a send is not free.
    ///
    /// Resend ACCEPTS the batch and then the answer is lost — a timeout, or something in front of it
    /// returning a 502. The send happened. A retry that looks like a NEW request sends it all again
    /// and a hundred people get the announcement twice, with nothing to show for it but complaints.
    ///
    /// So every attempt for a chunk carries the same Idempotency-Key, and this asserts exactly that:
    /// two requests reached the endpoint, and both carried one key.
    /// </summary>
    [Fact]
    public async Task A_retry_after_a_lost_answer_carries_the_same_idempotency_key()
    {
        (ResendEmailService service, FakeResendEndpoint endpoint, FakeTimeProvider clock) =
            Build(HttpStatusCode.OK, HttpStatusCode.OK);
        endpoint.TimeOutOn(HttpStatusCode.OK);   // the first accept, with its answer lost

        EmailBatchResult result = await RunAdvancingAsync(clock, service.SendBatchAsync(Mails(3)));

        endpoint.CallCount.Should().Be(2, "the lost answer is retried");
        endpoint.IdempotencyKeys.Should().HaveCount(2);
        endpoint.IdempotencyKeys[0].Should().NotBeNullOrEmpty("every send must carry a key");
        endpoint.IdempotencyKeys[1].Should().Be(endpoint.IdempotencyKeys[0],
            "a retry of the same chunk must be the SAME request to Resend, or the recipients get it twice");

        result.Sent.Should().Be(3);
    }

    /// <summary>
    /// The other side of telling a transport timeout from a cancel: when the CALLER really does ask
    /// us to stop — the worker shutting down — it must stop, not retry four times through it.
    /// </summary>
    [Fact]
    public async Task A_cancelled_send_stops_instead_of_retrying()
    {
        (ResendEmailService service, FakeResendEndpoint endpoint, _) = Build(HttpStatusCode.ServiceUnavailable);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        Func<Task> send = () => service.SendBatchAsync(Mails(1), cts.Token);

        await send.Should().ThrowAsync<OperationCanceledException>(
            "a cancelled send must stop, not keep trying while the process is shutting down");
        endpoint.CallCount.Should().BeLessThan(ResendEmailService.MaxAttempts,
            "it must not have worked through the whole retry schedule after being cancelled");
    }

    /// <summary>
    /// And the keys must differ BETWEEN chunks: a blast is several independent requests, so sharing
    /// one key would make the second chunk look like a repeat of the first and never be sent.
    /// </summary>
    [Fact]
    public async Task Each_chunk_gets_its_own_key()
    {
        (ResendEmailService service, FakeResendEndpoint endpoint, FakeTimeProvider clock) = Build();

        await RunAdvancingAsync(clock, service.SendBatchAsync(Mails(250)));

        endpoint.IdempotencyKeys.Should().HaveCount(3);
        endpoint.IdempotencyKeys.Distinct().Should().HaveCount(3,
            "three different chunks are three different sends, not one repeated");
    }

    [Fact]
    public async Task Recipients_are_sent_in_chunks_of_a_hundred()
    {
        (ResendEmailService service, FakeResendEndpoint endpoint, FakeTimeProvider clock) = Build();

        EmailBatchResult result = await RunAdvancingAsync(clock, service.SendBatchAsync(Mails(250)));

        endpoint.CallCount.Should().Be(3, "250 recipients in chunks of 100 is three requests");
        result.Sent.Should().Be(250);
    }

    /// <summary>
    /// The point of a per-recipient result: one chunk failing must not lose the others, and the
    /// caller has to be able to say WHICH addresses missed out.
    /// </summary>
    [Fact]
    public async Task A_failed_chunk_names_its_own_recipients_and_the_others_still_go()
    {
        // First chunk fine, second permanently refused, third fine.
        (ResendEmailService service, FakeResendEndpoint endpoint, FakeTimeProvider clock) =
            Build(HttpStatusCode.OK, HttpStatusCode.UnprocessableEntity, HttpStatusCode.OK);

        OutgoingEmail[] mails = Mails(250);
        EmailBatchResult result = await RunAdvancingAsync(clock, service.SendBatchAsync(mails));

        result.Outcomes.Should().HaveCount(250, "every recipient gets an answer, not just the ones that worked");
        result.Sent.Should().Be(150);
        result.Failed.Should().Be(100);

        // And it is the middle hundred that failed — the actual addresses, not just a count.
        string[] failed = result.Outcomes.Where(o => !o.Ok).Select(o => o.To).ToArray();
        failed.Should().BeEquivalentTo(mails.Skip(100).Take(100).Select(m => m.To));
    }
}
