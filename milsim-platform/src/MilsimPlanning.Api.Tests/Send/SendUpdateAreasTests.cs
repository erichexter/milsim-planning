using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// "Send changes" for the rest of G06 (#1066), through HTTP, against a real first send and the fake Tracking game:
/// a moved start, a moved AO, a new point, a unit rename and a new briefing version.
///
/// <para>THE QUESTIONS. Does a moved start move the game and its live walk-up code, and only then? Does a moved AO reach
/// the game? Does a new point reach it, while a leaders-only point never does? Is a rename greyed out until Tracking says
/// <c>units.rename</c>, and exact when it does? Does a briefing version carry only what a player may read?
/// Does an update move the saved baseline only for what it sent?</para>
/// </summary>
public class SendUpdateAreasTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private const string Meta = """{"apiVersion":"1.0.4","features":["me","joinCodes.kind"{0}]}""";
    private PlanningApiFactory _f = null!;
    private FakeTrackingGame _game = null!;
    private Person _owner = null!;
    private Guid _planId;
    private ReadySide _side = null!;
    private Guid _eventId;

    private static string MetaWith(params string[] features) => Meta.Replace("{0}", string.Concat(features.Select(f => $",\"{f}\"")));

    private async Task StartAsync(params string[] features)
    {
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Send:Enabled"] = "true" });
        _game = new FakeTrackingGame();
        _f.TrackingApi.Game = _game;
        _f.TrackingApi.On("GET meta", 200, MetaWith(features));
        (_owner, _planId) = await _f.NewPlanAsync();
        _game.OwnerEmail = _owner.Email.ToLowerInvariant();
        _side = await SendFixture.ReadyAsync(_f, _owner, _planId);
        await WaitAsync(() => _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/send", new { }));
        _eventId = _game.GameIds().Single();
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() { if (_f is not null) await SendFixture.DisposeSettledAsync(_f); }

    private string Api(string tail) => $"api/plans/{_planId}/send/{tail}";

    private async Task<string> WaitAsync(Func<Task<HttpResponseMessage>> start)
    {
        HttpResponseMessage first = await start();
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

    private async Task<string> UpdateAsync(params string[] keys)
    {
        _f.Clock.Advance(TimeSpan.FromMinutes(1));   // the app's clock is fixed: each job must be later than the last
        return await WaitAsync(() => _owner.Client.PostAsJsonAsync(Api("update"), new { keys, choices = new { } }));
    }

    private async Task<JsonElement[]> ChangesAsync()
    {
        HttpResponseMessage res = await _owner.Client.GetAsync(Api("changes"));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return [.. (await res.JsonAsync()).GetProperty("changes").EnumerateArray()];
    }

    private async Task<string[]> KeysAsync() => [.. (await ChangesAsync()).Select(c => c.GetProperty("key").GetString()!)];

    private Task PlanAsync(Action<FactionPlan> change) =>
        _f.DbAsync(async db => { change(await db.FactionPlans.SingleAsync(p => p.Id == _planId)); await db.SaveChangesAsync(); return 0; });

    private int Puts(string tail) => _f.TrackingApi.Requests.Count(r => r.Method == "PUT" && r.PathAndQuery == $"/events/{_eventId}{tail}");

    // ── The start ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_moved_start_moves_the_game_and_its_walk_up_code_and_nothing_else()
    {
        await StartAsync();
        DateTimeOffset before = _game.StartOf(_eventId);
        DateTimeOffset codeBefore = _game.JoinCodes(_eventId).Single().ExpiresAt;
        (await KeysAsync()).Should().NotContain("start", "the control: nothing moved yet");

        await PlanAsync(p => p.StartsOn = new DateOnly(2026, 12, 19));
        (await KeysAsync()).Should().Contain("start");

        (await UpdateAsync("start")).Should().Be("done");

        TimeSpan moved = _game.StartOf(_eventId) - before;
        moved.Should().Be(TimeSpan.FromDays(7), "Sat Dec 12 to Sat Dec 19, same hour");
        _game.JoinCodes(_eventId).Single().ExpiresAt.Should().Be(codeBefore + moved, "the walk-up code moves with the game");
        Puts("").Should().Be(1);
        (await KeysAsync()).Should().NotContain("start", "what was sent leaves the list");
    }

    [Fact]
    public async Task An_update_with_no_start_change_never_edits_the_game()
    {
        await StartAsync();
        await _f.DbAsync(async db => { (await db.EventPlayers.SingleAsync(x => x.FactionPlanId == _planId && x.Email == "larry@example.com")).Callsign = "LARRY2"; await db.SaveChangesAsync(); return 0; });
        (await UpdateAsync("callsign:larry@example.com")).Should().Be("done");
        Puts("").Should().Be(0);
    }

    // ── The AO ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_moved_AO_reaches_the_game_and_leaves_the_list()
    {
        await StartAsync();
        string wasAo = _game.BoundaryOf(_eventId)!;
        const string Moved = """{"type":"Polygon","coordinates":[[[-97.753,30.257],[-97.744,30.2562],[-97.7448,30.263],[-97.753,30.257]]]}""";
        (await _owner.Client.PutAsync($"api/plans/{_planId}/map/boundary", JsonContent.Create(JsonDocument.Parse(Moved).RootElement))).EnsureSuccessStatusCode();
        (await _owner.Client.PostAsync($"api/plans/{_planId}/map/tile-test", null)).EnsureSuccessStatusCode();
        (await KeysAsync()).Should().Contain("ao");

        (await UpdateAsync("ao")).Should().Be("done");

        _game.BoundaryOf(_eventId).Should().NotBe(wasAo).And.Contain("30.257");
        (await KeysAsync()).Should().NotContain("ao");
    }

    // ── Points ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_new_point_is_sent_and_a_leaders_only_point_never_is()
    {
        await StartAsync();
        async Task Add(string name, object audience) =>
            (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/map/pois",
                new { icon = "Rally", color = 0x22c55e, latE7 = 302_600_000, lonE7 = -977_600_000, radiusM = 0, objective = false, name, audience })).EnsureSuccessStatusCode();
        await Add("Water point", new { scope = "Faction" });
        await Add("Leaders stash", new { scope = "Leaders" });
        Guid water = await _f.DbAsync(async db => (await db.MapPois.SingleAsync(x => x.FactionPlanId == _planId && x.Name == "Water point")).Id);

        string[] keys = await KeysAsync();
        keys.Should().Contain($"point:{water}");
        keys.Should().HaveCount(1, "the leaders-only point is not in the list at all: nothing to tick, nothing to leak");

        (await UpdateAsync($"point:{water}")).Should().Be("done");

        _game.PointNames(_eventId).Should().Contain("Water point").And.NotContain("Leaders stash");
        (await KeysAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task A_changed_point_is_shown_greyed_because_Tracking_cannot_edit_a_point()
    {
        await StartAsync();
        await _f.DbAsync(async db => { (await db.MapPois.FirstAsync(x => x.FactionPlanId == _planId && x.Name == "Rally point")).LatE7 += 100_000; await db.SaveChangesAsync(); return 0; });
        int pois = _game.Counts(_eventId).Pois;
        JsonElement row = (await ChangesAsync()).Single();
        row.GetProperty("kind").GetString().Should().Be("point");
        row.GetProperty("sendable").GetBoolean().Should().BeFalse();
        string key = row.GetProperty("key").GetString()!;

        _f.Clock.Advance(TimeSpan.FromMinutes(1));
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(Api("update"), new { keys = new[] { key }, choices = new { } });
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        _game.Counts(_eventId).Pois.Should().Be(pois, "a second point would sit beside the old one");
        Puts("/pois").Should().Be(0);
    }

    [Fact]
    public async Task A_new_point_does_not_send_a_greyed_moved_point_again_and_the_baseline_keeps_it()
    {
        await StartAsync();
        // "Rally point" is moved in Planning: greyed, because Tracking cannot edit a point.
        await _f.DbAsync(async db => { (await db.MapPois.FirstAsync(x => x.FactionPlanId == _planId && x.Name == "Rally point")).LatE7 += 100_000; await db.SaveChangesAsync(); return 0; });
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/map/pois",
            new { icon = "Rally", color = 0x22c55e, latE7 = 302_600_000, lonE7 = -977_600_000, radiusM = 0, objective = false, name = "Water point", audience = new { scope = "Faction" } })).EnsureSuccessStatusCode();
        Guid water = await _f.DbAsync(async db => (await db.MapPois.SingleAsync(x => x.FactionPlanId == _planId && x.Name == "Water point")).Id);
        Guid rally = await _f.DbAsync(async db => (await db.MapPois.FirstAsync(x => x.FactionPlanId == _planId && x.Name == "Rally point")).Id);
        int pois = _game.Counts(_eventId).Pois;

        (await UpdateAsync($"point:{water}")).Should().Be("done");

        _game.Counts(_eventId).Pois.Should().Be(pois + 1, "only the new point is created; the moved one is not created again");
        _game.PointNames(_eventId).Count(n => n == "Rally point").Should().Be(1, "no second Rally point");
        string[] keys = await KeysAsync();
        keys.Should().Contain($"point:{rally}", "the greyed row is the promise 'stays in Planning': it is still on the list");
        keys.Should().NotContain($"point:{water}");
    }

    [Fact]
    public async Task A_removed_point_stays_on_the_list_after_a_new_point_is_sent()
    {
        await StartAsync();
        Guid rally = await _f.DbAsync(async db => (await db.MapPois.FirstAsync(x => x.FactionPlanId == _planId && x.Name == "Rally point")).Id);
        await _f.DbAsync(async db => { db.MapPois.Remove(await db.MapPois.SingleAsync(x => x.Id == rally)); await db.SaveChangesAsync(); return 0; });
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/map/pois",
            new { icon = "Rally", color = 0x22c55e, latE7 = 302_600_000, lonE7 = -977_600_000, radiusM = 0, objective = false, name = "Water point", audience = new { scope = "Faction" } })).EnsureSuccessStatusCode();
        Guid water = await _f.DbAsync(async db => (await db.MapPois.SingleAsync(x => x.FactionPlanId == _planId && x.Name == "Water point")).Id);

        (await UpdateAsync($"point:{water}")).Should().Be("done");

        _game.PointNames(_eventId).Should().Contain("Rally point", "Tracking cannot remove it, so it stays there");
        (await KeysAsync()).Should().Contain($"point:{rally}", "the removal is still listed, greyed, with its reason");
    }

    // ── Unit rename ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_rename_is_greyed_out_while_Tracking_lacks_the_feature()
    {
        await StartAsync();   // /meta lists no units.rename
        await _f.DbAsync(async db => { (await db.Squads.SingleAsync(s => s.Id == _side.ViperSquad)).Name = "1-1 Viper II"; await db.SaveChangesAsync(); return 0; });
        JsonElement row = (await ChangesAsync()).Single(c => c.GetProperty("kind").GetString() == "unitRename");
        row.GetProperty("sendable").GetBoolean().Should().BeFalse();
        row.GetProperty("detail").GetString().Should().Be("Tracking cannot rename a unit yet. Stays in Planning.");

        _f.Clock.Advance(TimeSpan.FromMinutes(1));
        (await _owner.Client.PostAsJsonAsync(Api("update"), new { keys = new[] { row.GetProperty("key").GetString() }, choices = new { } })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        Puts("/units/2").Should().Be(0);
        _game.UnitNames(_eventId).Should().Contain("Squad:1-1 Viper");
    }

    [Fact]
    public async Task A_rename_renames_the_unit_in_the_game_and_makes_no_second_unit()
    {
        await StartAsync("units.rename");
        await _f.DbAsync(async db => { (await db.Squads.SingleAsync(s => s.Id == _side.ViperSquad)).Name = "1-1 Viper II"; await db.SaveChangesAsync(); return 0; });
        JsonElement row = (await ChangesAsync()).Single(c => c.GetProperty("kind").GetString() == "unitRename");
        row.GetProperty("sendable").GetBoolean().Should().BeTrue();
        int units = _game.Counts(_eventId).Units;

        (await UpdateAsync(row.GetProperty("key").GetString()!)).Should().Be("done");

        _game.UnitNames(_eventId).Should().Contain("Squad:1-1 Viper II").And.NotContain("Squad:1-1 Viper");
        _game.Counts(_eventId).Units.Should().Be(units, "a rename is not a new unit");
        (await KeysAsync()).Should().NotContain(k => k.StartsWith("unit:"));
    }

    // ── Briefing ────────────────────────────────────────────────────────────────────────────────

    private Task SectionsAsync(string body) => _f.DbAsync(async db =>
    {
        db.InfoSections.AddRange(
            new InfoSection { Id = Guid.NewGuid(), FactionPlanId = _planId, Title = "Co-leaders plan", PublishedTitle = "Co-leaders plan", PublishedBodyMarkdown = "COLEADER-SECRET", PublishedAt = DateTimeOffset.UtcNow, Audience = BriefingAudience.CoLeaders, PublishedAudience = BriefingAudience.CoLeaders, InTracking = true, Order = 8 },
            new InfoSection { Id = Guid.NewGuid(), FactionPlanId = _planId, Title = "Schedule", PublishedTitle = "Schedule", PublishedBodyMarkdown = body, PublishedAt = DateTimeOffset.UtcNow, InTracking = true, Order = 9 });
        await db.SaveChangesAsync();
        return 0;
    });

    [Fact]
    public async Task A_briefing_change_is_greyed_out_while_Tracking_lacks_the_event_briefing()
    {
        await StartAsync();
        await SectionsAsync("Gate 06:30");
        JsonElement row = (await ChangesAsync()).Single();
        row.GetProperty("kind").GetString().Should().Be("briefing");
        row.GetProperty("sendable").GetBoolean().Should().BeFalse();
        row.GetProperty("tag").GetString().Should().Be("NEW TRACKING WORK");
        _game.Briefings.Should().BeEmpty();
    }

    [Fact]
    public async Task A_briefing_version_carries_what_a_player_may_read_and_never_a_coleaders_section()
    {
        await StartAsync("events.briefing");
        await SectionsAsync("Gate 06:30");
        string[] keys = await KeysAsync();
        keys.Should().ContainSingle(k => k.StartsWith("briefing:"), "the co-leaders section is not in the list");

        (await UpdateAsync(keys.Single())).Should().Be("done");

        string sent = _game.Briefings.Should().ContainSingle().Which;
        sent.Should().Contain("Gate 06:30").And.Contain("Schedule");
        sent.Should().NotContain("COLEADER-SECRET");
        (await KeysAsync()).Should().BeEmpty();
    }

    // ── Who may see the list, and the baseline ──────────────────────────────────────────────────

    [Fact]
    public async Task A_plain_player_cannot_read_the_list_with_a_leaders_only_change_and_a_co_leader_can()
    {
        await StartAsync();
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/map/pois",
            new { icon = "Rally", color = 0x22c55e, latE7 = 302_600_000, lonE7 = -977_600_000, radiusM = 0, objective = false, name = "Leaders stash", audience = new { scope = "Leaders" } })).EnsureSuccessStatusCode();
        await PlanAsync(p => p.StartsOn = new DateOnly(2026, 12, 19));

        foreach (Person who in new[] { _side.Dana, await _f.PersonAsync() })
        {
            HttpResponseMessage res = await who.Client.GetAsync(Api("changes"));
            res.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
            (await res.Content.ReadAsStringAsync()).Should().NotContain("Leaders stash");
        }
        HttpResponseMessage control = await _side.Atlas.Client.GetAsync(Api("changes"));
        control.StatusCode.Should().Be(HttpStatusCode.OK, "the control: staff reads the same list");
        (await control.Content.ReadAsStringAsync()).Should().Contain("\"start\"").And.NotContain("Leaders stash");
    }

    [Fact]
    public async Task An_update_of_the_start_leaves_the_unsent_map_change_on_the_list()
    {
        await StartAsync();
        await PlanAsync(p => { p.StartsOn = new DateOnly(2026, 12, 19); p.GridCellMeters = 200; });
        (await UpdateAsync("start")).Should().Be("done");
        (await KeysAsync()).Should().Equal("grid");
    }
}
