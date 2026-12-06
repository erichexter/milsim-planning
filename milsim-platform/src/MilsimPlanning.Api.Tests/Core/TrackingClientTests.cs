using System.Net;
using System.Text;
using FluentAssertions;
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

    private static (TrackingClient Client, Stub Stub) Make(Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var stub = new Stub(answer);
        return (new TrackingClient(new HttpClient(stub) { BaseAddress = new Uri("http://127.0.0.1:5199/") }), stub);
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
}
