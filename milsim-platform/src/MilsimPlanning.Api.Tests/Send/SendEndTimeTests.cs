using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Send;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// T2, the end time and time zone (#1062), Planning's side. Tracking's own work is airsoft-app#23.
///
/// <para>THE QUESTIONS. Does the send job put the end and the zone in <c>POST /events</c> when Tracking's /meta lists
/// <c>events.endsAtTimeZone</c>, and leave BOTH names out of the body when it does not? Does a moved start send them
/// too? Is an end that is not after the start never sent, so a wrong end cannot stop the send?</para>
///
/// <para>The "no feature" cases are the controls: a job that always sent the fields would pass the first test and go
/// red on the second.</para>
/// </summary>
public class SendEndTimeTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private const string Meta = """{"apiVersion":"1.0.4","features":["me","joinCodes.kind"{0}]}""";
    private PlanningApiFactory _f = null!;
    private FakeTrackingGame _game = null!;
    private Person _owner = null!;
    private Guid _planId;

    private async Task StartAsync(bool withFeature, Action<FactionPlan>? change = null)
    {
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Send:Enabled"] = "true" });
        _game = new FakeTrackingGame();
        _f.TrackingApi.Game = _game;
        _f.TrackingApi.On("GET meta", 200, Meta.Replace("{0}", withFeature ? $",\"{TrackingFeatures.EndsAtTimeZone}\"" : ""));
        (_owner, _planId) = await _f.NewPlanAsync();
        _game.OwnerEmail = _owner.Email.ToLowerInvariant();
        await SendFixture.ReadyAsync(_f, _owner, _planId);
        if (change is not null) await PlanAsync(change);
        (await RunAsync("send", new { })).Should().Be("done");
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() { if (_f is not null) await SendFixture.DisposeSettledAsync(_f); }

    private Task PlanAsync(Action<FactionPlan> change) =>
        _f.DbAsync(async db => { change(await db.FactionPlans.SingleAsync(p => p.Id == _planId)); await db.SaveChangesAsync(); return 0; });

    private async Task<string> RunAsync(string tail, object body)
    {
        _f.Clock.Advance(TimeSpan.FromMinutes(1));
        HttpResponseMessage first = await _owner.Client.PostAsJsonAsync(tail == "send" ? $"api/plans/{_planId}/send" : $"api/plans/{_planId}/send/{tail}", body);
        first.StatusCode.Should().Be(HttpStatusCode.Accepted, await first.Content.ReadAsStringAsync());
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            HttpResponseMessage res = await _owner.Client.GetAsync($"api/plans/{_planId}/send");
            if (res.StatusCode == HttpStatusCode.OK)
            {
                string state = (await res.JsonAsync()).GetProperty("state").GetString()!;
                if (state is "done" or "stopped") return state;
            }
            DateTime.UtcNow.Should().BeBefore(until, "the job should end");
            await Task.Delay(100);
        }
    }

    private JsonElement Sent(string method, string path) =>
        JsonDocument.Parse(_f.TrackingApi.Requests.Last(r => r.Method == method && r.PathAndQuery == path).Body!).RootElement;

    [Fact]
    public async Task The_first_send_carries_the_end_and_the_zone_when_Tracking_lists_the_feature()
    {
        await StartAsync(withFeature: true);
        JsonElement body = Sent("POST", "/events");
        // Sun Dec 13 13:00 in Chicago (UTC-6 in December) is 19:00 UTC.
        body.GetProperty("endsAt").GetDateTimeOffset().Should().Be(new DateTimeOffset(2026, 12, 13, 19, 0, 0, TimeSpan.Zero));
        body.GetProperty("timeZone").GetString().Should().Be("America/Chicago");
    }

    [Fact]
    public async Task The_first_send_leaves_both_names_out_when_Tracking_does_not_list_the_feature()
    {
        await StartAsync(withFeature: false);
        JsonElement body = Sent("POST", "/events");
        body.TryGetProperty("endsAt", out _).Should().BeFalse("an older Tracking must never see the name");
        body.TryGetProperty("timeZone", out _).Should().BeFalse();
        body.GetProperty("startsAt").GetDateTimeOffset().Should().Be(new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero), "the control: the rest of the body is unchanged");
    }

    [Fact]
    public async Task An_end_that_is_not_after_the_start_is_not_sent_and_the_send_still_works()
    {
        await StartAsync(withFeature: true, p => { p.EndsOn = p.StartsOn; p.EndsAtTime = new TimeOnly(8, 0); });
        JsonElement body = Sent("POST", "/events");
        body.TryGetProperty("endsAt", out _).Should().BeFalse();
        body.TryGetProperty("timeZone", out _).Should().BeFalse();
    }

    [Fact]
    public async Task A_moved_start_sends_the_end_and_the_zone_with_it_only_when_the_feature_is_listed()
    {
        await StartAsync(withFeature: true);
        await PlanAsync(p => { p.StartsOn = new DateOnly(2026, 12, 19); p.EndsOn = new DateOnly(2026, 12, 20); });
        (await RunAsync("update", new { keys = new[] { "start" }, choices = new { } })).Should().Be("done");
        JsonElement put = Sent("PUT", $"/events/{_game.GameIds().Single()}");
        put.GetProperty("endsAt").GetDateTimeOffset().Should().Be(new DateTimeOffset(2026, 12, 20, 19, 0, 0, TimeSpan.Zero));
        put.GetProperty("timeZone").GetString().Should().Be("America/Chicago");
    }

    [Fact]
    public async Task A_moved_start_without_the_feature_sends_neither()
    {
        await StartAsync(withFeature: false);
        await PlanAsync(p => { p.StartsOn = new DateOnly(2026, 12, 19); p.EndsOn = new DateOnly(2026, 12, 20); });
        (await RunAsync("update", new { keys = new[] { "start" }, choices = new { } })).Should().Be("done");
        JsonElement put = Sent("PUT", $"/events/{_game.GameIds().Single()}");
        put.TryGetProperty("endsAt", out _).Should().BeFalse();
        put.TryGetProperty("timeZone", out _).Should().BeFalse();
        put.GetProperty("startsAt").GetDateTimeOffset().Should().Be(new DateTimeOffset(2026, 12, 19, 15, 0, 0, TimeSpan.Zero));
    }

    // ── The pure rule ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public void EndUtc_is_the_end_in_the_plans_zone_and_null_unless_after_the_start()
    {
        DateTimeOffset? start = TrackingSendPlan.StartUtc(new DateOnly(2026, 7, 11), new TimeOnly(9, 0), "America/Chicago");
        TrackingSendPlan.EndUtc(new DateOnly(2026, 7, 11), new TimeOnly(17, 0), "America/Chicago", start)
            .Should().Be(new DateTimeOffset(2026, 7, 11, 22, 0, 0, TimeSpan.Zero), "July is UTC-5");
        TrackingSendPlan.EndUtc(new DateOnly(2026, 7, 11), new TimeOnly(9, 0), "America/Chicago", start).Should().BeNull("equal is not after");
        TrackingSendPlan.EndUtc(null, new TimeOnly(17, 0), "America/Chicago", start).Should().BeNull();
        TrackingSendPlan.EndUtc(new DateOnly(2026, 7, 11), new TimeOnly(17, 0), "Mars/Olympus", start).Should().BeNull();
    }
}
