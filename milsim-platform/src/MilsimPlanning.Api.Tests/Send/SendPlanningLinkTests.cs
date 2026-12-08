using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Send;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// T3, the Planning side (#1061): the first send tells Tracking where the game was planned, but only when
/// Tracking's /meta lists <c>events.planningLink</c>, and only with a URL Tracking will accept.
///
/// <para>THE QUESTIONS. With the feature, does the game hold the plan's id, URL, side and event name? Without it,
/// is the body the same as before (no planning field at all) and the send still done? Is a URL outside the one
/// prefix kept off the wire? Does the client refuse a bad link before it sends anything?</para>
/// </summary>
public class SendPlanningLinkTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>
{
    private const string Meta = """{"apiVersion":"1.0.4","features":["me","joinCodes.kind"{0}]}""";
    // The value in deploy/wolf-prime/compose.yml. It ends in /plan; a root address here hid #1270.
    private const string Real = "https://blufor.hexception.com/plan";

    private async Task<(PlanningApiFactory F, FakeTrackingGame Game, Guid PlanId, Guid EventId)> FirstSendAsync(bool feature, string baseUrl)
    {
        var f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Send:Enabled"] = "true", ["Planning:PublicBaseUrl"] = baseUrl });
        var game = new FakeTrackingGame();
        f.TrackingApi.Game = game;
        f.TrackingApi.On("GET meta", 200, Meta.Replace("{0}", feature ? ",\"events.planningLink\"" : ""));
        (Person owner, Guid planId) = await f.NewPlanAsync();
        game.OwnerEmail = owner.Email.ToLowerInvariant();
        await SendFixture.ReadyAsync(f, owner, planId);

        HttpResponseMessage start = await owner.Client.PostAsJsonAsync($"api/plans/{planId}/send", new { });
        start.StatusCode.Should().Be(HttpStatusCode.Accepted, await start.Content.ReadAsStringAsync());
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            HttpResponseMessage res = await owner.Client.GetAsync($"api/plans/{planId}/send");
            if (res.StatusCode == HttpStatusCode.OK)
            {
                string state = (await res.JsonAsync()).GetProperty("state").GetString()!;
                if (state is "done" or "stopped") { state.Should().Be("done"); break; }
            }
            DateTime.UtcNow.Should().BeBefore(until, "the job should end");
            await Task.Delay(100);
        }
        return (f, game, planId, game.GameIds().Single());
    }

    [Fact]
    public async Task With_the_feature_the_game_holds_the_plan_link()
    {
        (PlanningApiFactory f, FakeTrackingGame game, Guid planId, Guid eventId) = await FirstSendAsync(true, Real);
        await using var cleanup = SendFixture.Drained(f);
        var link = game.PlanningOf(eventId);
        link["planningEventId"].Should().Be(planId.ToString());
        link["planningUrl"].Should().Be($"{Real}/plans/{planId}");
        link["planningSide"].Should().Be("Raven");
        link["planningEventName"].Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Without_the_feature_nothing_planning_is_sent_and_the_send_is_done()
    {
        (PlanningApiFactory f, FakeTrackingGame game, _, Guid eventId) = await FirstSendAsync(false, Real);
        await using var cleanup = SendFixture.Drained(f);
        game.PlanningOf(eventId).Should().BeEmpty();
        // A body with no planning field is what an older Tracking has always been sent.
        SeenRequest create = f.TrackingApi.Requests.Single(r => r.Method == "POST" && r.PathAndQuery == "/events");
        create.Body.Should().NotContain("planning", because: "an older Tracking must see the same body as before");
    }

    [Fact]
    public async Task A_public_address_outside_the_prefix_keeps_the_link_off_the_wire()
    {
        // The test factory's own address is not under blufor.hexception.com/plan/, so Tracking would refuse it.
        (PlanningApiFactory f, FakeTrackingGame game, _, Guid eventId) = await FirstSendAsync(true, "https://blufor.example.invalid");
        await using var cleanup = SendFixture.Drained(f);
        game.PlanningOf(eventId).Should().BeEmpty();
        f.TrackingApi.Requests.Single(r => r.Method == "POST" && r.PathAndQuery == "/events").Body.Should().NotContain("planning");
    }

    /// <summary>
    /// #1060 (T7): with the deploy value, the first order links the help page at the site root. A link built under
    /// "/plan" (the #1270 fault) or an order without the link fails this. The order Tracking holds is read back.
    /// </summary>
    [Fact]
    public async Task With_the_deploy_value_the_first_order_links_the_help_page()
    {
        (PlanningApiFactory f, _, _, _) = await FirstSendAsync(false, Real);
        await using var cleanup = SendFixture.Drained(f);
        SeenRequest post = f.TrackingApi.Requests.Single(r => r.Method == "POST" && r.PathAndQuery.EndsWith("/orders"));
        System.Text.Json.JsonDocument.Parse(post.Body!).RootElement.GetProperty("text").GetString()
            .Should().Be("Download the event map before you drive out. Help page: https://blufor.hexception.com/airsoft/help/download-map");
    }

    [Theory]
    [InlineData("http://blufor.hexception.com/plan/plans/x")]
    [InlineData("https://blufor.hexception.com.evil.example/plan/x")]
    [InlineData("https://evil.example/plan/")]
    public async Task The_client_refuses_a_link_outside_the_prefix_and_sends_nothing(string url)
    {
        var server = new FakeTrackingApiServer();
        (TrackingApiClient api, _) = server.Client();
        var link = new TrackingPlanningLink(Guid.NewGuid(), url, "Raven", "OP");
        var ex = (await FluentActions.Awaiting(() => api.CreateEventAsync(new TrackingToken("bft_x"), new("OP", null, DateTimeOffset.UtcNow.AddDays(1), Link: link), default))
            .Should().ThrowAsync<TrackingCapException>()).Which;
        ex.Violations.Should().Contain(v => v.Field == "planningUrl");
        server.Requests.Should().BeEmpty();

        // Control: the right prefix passes the check and is sent.
        server.On("POST events", 201, TrackingFixtures.Created);
        await api.CreateEventAsync(new TrackingToken("bft_x"), new("OP", null, DateTimeOffset.UtcNow.AddDays(1),
            Link: link with { Url = Real + "/plans/x" }), default);
        server.Requests.Single().Body.Should().Contain("\"planningUrl\":\"https://blufor.hexception.com/plan/plans/x\"");
    }
}
