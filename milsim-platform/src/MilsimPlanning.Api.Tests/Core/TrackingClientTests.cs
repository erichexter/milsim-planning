using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using MilsimPlanning.Api.Auth;

namespace MilsimPlanning.Api.Tests.Core;

/// <summary>Unit tests for the server-to-server call to Tracking's GET /me (T0).</summary>
public class TrackingClientTests
{
    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public HttpRequestMessage? Last;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Last = request;
            return Task.FromResult(answer(request));
        }
    }

    /// <summary>An IHttpClientFactory over one stub, so TrackingMeta can be given a /meta answer.</summary>
    private sealed class OneClient(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    /// <summary>
    /// A TrackingMeta whose /meta says whatever the test needs. `null` means Tracking could not be
    /// asked at all, which is a different thing from "the feature is not there" and has its own test.
    /// </summary>
    private static TrackingMeta Meta(string? metaJson)
    {
        var handler = new Stub(_ =>
            metaJson is null
                ? throw new HttpRequestException("no answer")
                : Json(HttpStatusCode.OK, metaJson));
        return new TrackingMeta(
            new OneClient(handler),
            new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["Tracking:BaseUrl"] = "http://127.0.0.1:5199/" }).Build(),
            new MemoryCache(new MemoryCacheOptions()));
    }

    private static (TrackingClient Client, Stub Stub) Make(
        Func<HttpRequestMessage, HttpResponseMessage> answer,
        string? metaJson = "{\"apiVersion\":\"1.0.3\",\"features\":[\"auth.enter\",\"me\"]}")
    {
        var stub = new Stub(answer);
        return (
            new TrackingClient(
                new HttpClient(stub) { BaseAddress = new Uri("http://127.0.0.1:5199/") },
                Meta(metaJson)),
            stub);
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task Sends_the_bearer_to_GET_me_and_reads_the_answer()
    {
        Guid id = Guid.NewGuid();
        (TrackingClient c, Stub s) = Make(_ => Json(HttpStatusCode.OK,
            $"{{\"userId\":\"{id}\",\"email\":\"a@example.com\",\"via\":\"apiToken\",\"token\":{{\"id\":\"{Guid.Empty}\",\"name\":\"Claude\",\"scope\":\"read\"}}}}"));
        TrackingMe? me = await c.GetMeAsync("tok", CancellationToken.None);
        me!.UserId.Should().Be(id);
        me.Token!.Name.Should().Be("Claude");
        s.Last!.RequestUri!.ToString().Should().Be("http://127.0.0.1:5199/me");
        s.Last.Headers.Authorization!.ToString().Should().Be("Bearer tok");
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_refusal_is_null(HttpStatusCode code)
    {
        (TrackingClient c, _) = Make(_ => new HttpResponseMessage(code));
        (await c.GetMeAsync("tok", CancellationToken.None)).Should().BeNull();
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.NotFound)]   // a Tracking without T0
    public async Task Other_failures_are_unavailable_not_refused(HttpStatusCode code)
    {
        (TrackingClient c, _) = Make(_ => new HttpResponseMessage(code));
        Func<Task> act = () => c.GetMeAsync("tok", CancellationToken.None);
        await act.Should().ThrowAsync<TrackingUnavailableException>();
    }

    [Fact]
    public async Task A_dead_connection_is_unavailable()
    {
        (TrackingClient c, _) = Make(_ => throw new HttpRequestException("connection refused"));
        Func<Task> act = () => c.GetMeAsync("tok", CancellationToken.None);
        await act.Should().ThrowAsync<TrackingUnavailableException>();
    }

    [Fact]
    public async Task An_answer_without_a_user_is_unavailable()
    {
        (TrackingClient c, _) = Make(_ => Json(HttpStatusCode.OK, "{\"email\":\"\"}"));
        Func<Task> act = () => c.GetMeAsync("tok", CancellationToken.None);
        await act.Should().ThrowAsync<TrackingUnavailableException>();
    }

    /* #972: a Tracking that predates T0 has no GET /me and answers 404.
     *
     * Planning used to report that as "BLUFOR could not be reached. Try again in a moment." -- which
     * sent every person into the same retry loop for as long as that version stayed deployed.
     * Tracking is not unreachable: it is answering, and it is too old. */

    [Fact]
    public async Task A_404_from_a_Tracking_without_me_says_so_instead_of_blaming_the_network()
    {
        (TrackingClient c, _) = Make(
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            metaJson: "{\"apiVersion\":\"1.0.2\",\"features\":[\"auth.enter\"]}");

        Func<Task> call = () => c.GetMeAsync("tok", CancellationToken.None);

        (await call.Should().ThrowAsync<TrackingFeatureMissingException>())
            .Which.Feature.Should().Be("me");
    }

    [Fact]
    public async Task A_404_from_a_Tracking_that_DOES_advertise_me_is_still_treated_as_a_fault()
    {
        /* The feature is there, so this 404 is something else -- a proxy, a path change, a bad
         * base URL. Calling that "your Tracking is too old" would send somebody upgrading a server
         * that is already new enough. */
        (TrackingClient c, _) = Make(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        Func<Task> call = () => c.GetMeAsync("tok", CancellationToken.None);

        await call.Should().ThrowAsync<TrackingUnavailableException>();
    }

    [Fact]
    public async Task A_404_while_meta_cannot_be_reached_is_NOT_called_too_old()
    {
        /* The case that decides whether this is an improvement or a new way to be wrong. If Tracking
         * is restarting, /me 404s through a proxy and /meta cannot be asked at all. "I could not ask"
         * is not "the feature is missing", and telling an operator their server needs upgrading in
         * the middle of a ten-second restart is worse than the message it replaced. */
        (TrackingClient c, _) = Make(_ => new HttpResponseMessage(HttpStatusCode.NotFound), metaJson: null);

        Func<Task> call = () => c.GetMeAsync("tok", CancellationToken.None);

        await call.Should().ThrowAsync<TrackingUnavailableException>();
    }

    [Fact]
    public async Task The_happy_path_never_asks_for_meta()
    {
        /* Paying for a second request on every sign-in to guard against a deployment mistake is the
         * wrong trade. /meta is consulted only when /me has already failed. */
        int metaCalls = 0;
        var counting = new Stub(_ =>
        {
            metaCalls += 1;
            return Json(HttpStatusCode.OK, "{\"features\":[\"me\"]}");
        });
        var meta = new TrackingMeta(
            new OneClient(counting),
            new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["Tracking:BaseUrl"] = "http://127.0.0.1:5199/" }).Build(),
            new MemoryCache(new MemoryCacheOptions()));
        Guid id = Guid.NewGuid();
        var client = new TrackingClient(
            new HttpClient(new Stub(_ => Json(HttpStatusCode.OK, $"{{\"userId\":\"{id}\",\"email\":\"a@example.com\"}}")))
            { BaseAddress = new Uri("http://127.0.0.1:5199/") },
            meta);

        await client.GetMeAsync("tok", CancellationToken.None);

        metaCalls.Should().Be(0);
    }
}
