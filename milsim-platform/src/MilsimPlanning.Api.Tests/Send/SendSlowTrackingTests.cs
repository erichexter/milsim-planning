using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using MilsimPlanning.Api.Send;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// A send against a SLOW Tracking (#1282). The flake in #1282 showed only on a loaded machine, so these tests
/// make Tracking slow on purpose, on every run, instead of hoping the machine is busy.
///
/// <para>THE QUESTIONS THIS ANSWERS. When Tracking applies a write but answers after the client gave up (a
/// real timeout, not a thrown fake), does the retry add a second order, point, zone, unit or roster row? When
/// every call is slow, does one send still make each write once?</para>
///
/// <para>WHY A SHORT TIMEOUT. The host's Tracking client waits 30 s. Here it waits 2 s, so a late answer
/// costs 2 s and not 30. Every other call in the fake answers in milliseconds, far inside 2 s.</para>
/// </summary>
public class SendSlowTrackingTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private static readonly TimeSpan ClientTimeout = TimeSpan.FromSeconds(2);

    private PlanningApiFactory _f = null!;
    private FakeTrackingGame _game = null!;
    private Person _owner = null!;
    private Guid _planId;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Send:Enabled"] = "true" },
            s => s.AddHttpClient<ITrackingApi, TrackingApiClient>().ConfigureHttpClient(c => c.Timeout = ClientTimeout));
        _game = new FakeTrackingGame();
        _f.TrackingApi.Game = _game;
        (_owner, _planId) = await _f.NewPlanAsync();
        _game.OwnerEmail = _owner.Email.ToLowerInvariant();
        await SendFixture.ReadyAsync(_f, _owner, _planId);
    }

    // One database serves the class, as in SendJobTests: a job still live here would run on the next test's host.
    public async Task DisposeAsync()
    {
        try { await SendFixture.SettleAsync(_f, TimeSpan.FromSeconds(60)); }
        finally { await _f.DisposeAsync(); }
    }

    private string Route(string path = "") => $"api/plans/{_planId}/send{path}";

    private IEnumerable<SeenRequest> TrackingCalls => _f.TrackingApi.Requests.Where(r => r.PathAndQuery.StartsWith("/events"));

    private async Task PostAsync(string path)
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(Route(path), new { });
        res.StatusCode.Should().Be(HttpStatusCode.Accepted, await res.Content.ReadAsStringAsync());
    }

    private async Task<JsonElement> WaitAsync(params string[] states)
    {
        DateTime until = DateTime.UtcNow.AddSeconds(90);
        while (true)
        {
            HttpResponseMessage res = await _owner.Client.GetAsync(Route());
            if (res.StatusCode == HttpStatusCode.OK)
            {
                JsonElement job = await res.JsonAsync();
                if (states.Contains(job.GetProperty("state").GetString())) return job;
                if (DateTime.UtcNow > until) throw new TimeoutException($"the send stayed {job.GetProperty("state").GetString()}: {job}");
            }
            await Task.Delay(100);
        }
    }

    /* A LATE ANSWER IS THE DANGEROUS ONE. Tracking has the thing; the job saw a timeout and stopped. If the retry
     * trusted its own notes it would post again. Each part reads Tracking first, so the retry finds the thing there.
     * An order is safe by its clientId; points, zones, units and roster rows are safe only by that read. */
    [Theory]
    [InlineData("POST orders", 0)]
    [InlineData("POST pois", 1)]      // the 2nd point is made and its answer comes too late
    [InlineData("POST zones", 0)]
    [InlineData("POST units", 2)]
    [InlineData("POST roster", 0)]
    [InlineData("PUT boundary", 0)]
    public async Task A_write_that_Tracking_applied_but_answered_too_late_is_not_made_twice_by_the_retry(string route, int afterCalls)
    {
        _game.Inject(route, afterCalls, Fault.Late);
        await PostAsync("");
        JsonElement stopped = await WaitAsync("stopped", "done");
        stopped.GetProperty("state").GetString().Should().Be("stopped", $"{route} answered after the client's timeout: {stopped}");
        stopped.GetProperty("error").GetString().Should().Contain("did not answer", "a timeout is Tracking not answering, not a refusal");

        _game.ClearFaults();
        await PostAsync("/retry");
        JsonElement done = await WaitAsync("done", "stopped");
        done.GetProperty("state").GetString().Should().Be("done", done.ToString());

        Guid id = _game.GameIds().Should().ContainSingle().Subject;
        var c = _game.Counts(id);
        (c.Units, c.Pois, c.Zones, c.Orders, c.Members).Should().Be((5, 3, 1, 1, 6), "the late write was already in Tracking, and the retry did not add it again");
        _game.PointNames(id).Should().OnlyHaveUniqueItems();
    }

    /* The test in #1282 asserted Single() on PUT /boundary, PUT /grid and POST /orders and failed only under load.
     * Here every call waits, so the send is slow on every run. One send must still make each write once. */
    [Fact]
    public async Task A_send_against_a_slow_Tracking_makes_each_write_once()
    {
        _game.Latency = TimeSpan.FromMilliseconds(40);
        await PostAsync("");
        JsonElement done = await WaitAsync("done", "stopped");
        done.GetProperty("state").GetString().Should().Be("done", done.ToString());

        TrackingCalls.Should().ContainSingle(c => c.Method == "PUT" && c.PathAndQuery.EndsWith("/boundary"));
        TrackingCalls.Should().ContainSingle(c => c.Method == "PUT" && c.PathAndQuery.EndsWith("/grid"));
        TrackingCalls.Should().ContainSingle(c => c.Method == "POST" && c.PathAndQuery.EndsWith("/orders"));
        TrackingCalls.Should().ContainSingle(c => c.Method == "POST" && c.PathAndQuery == "/events", "one game");

        Guid id = _game.GameIds().Should().ContainSingle().Subject;
        var counts = _game.Counts(id);
        (counts.Units, counts.Pois, counts.Zones, counts.Orders, counts.Members).Should().Be((5, 3, 1, 1, 6));
        TrackingCalls.Count(c => c.Method == "POST" && c.PathAndQuery.EndsWith("/pois")).Should().Be(counts.Pois, "one POST per point");
        TrackingCalls.Count(c => c.Method == "POST" && c.PathAndQuery.EndsWith("/zones")).Should().Be(counts.Zones, "one POST per zone");
        TrackingCalls.Count(c => c.Method == "POST" && c.PathAndQuery.EndsWith("/units")).Should().Be(counts.Units, "one POST per unit");
    }
}
