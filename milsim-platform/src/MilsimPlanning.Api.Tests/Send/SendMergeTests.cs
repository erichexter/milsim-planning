using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// Send into a Tracking game the sender already owns, with a roster merge preview (Q23, #1053), against
/// <see cref="FakeTrackingGame"/>. Three questions. Does the preview count what the send then does, by
/// reading the game and not the job's word? Is the owner's row, and any higher role, left alone? Is the
/// preview read-only and for staff in a session only?
/// </summary>
public class SendMergeTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private FakeTrackingGame _game = null!;
    private Person _owner = null!;
    private Guid _planId;
    private ReadySide _side = null!;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Send:Enabled"] = "true" });
        _game = new FakeTrackingGame();
        _f.TrackingApi.Game = _game;
        (_owner, _planId) = await _f.NewPlanAsync();
        _game.OwnerEmail = _owner.Email.ToLowerInvariant();
        _side = await SendFixture.ReadyAsync(_f, _owner, _planId);
    }

    public async Task DisposeAsync() => await SendFixture.DisposeSettledAsync(_f);

    private string Route(string path) => $"api/plans/{_planId}/send{path}";

    private async Task<JsonElement> SendIntoAsync(Guid game)
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(Route(""), new { into = game.ToString() });
        res.StatusCode.Should().Be(HttpStatusCode.Accepted, await res.Content.ReadAsStringAsync());
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            JsonElement job = await (await _owner.Client.GetAsync(Route(""))).JsonAsync();
            string state = job.GetProperty("state").GetString()!;
            if (state is "done" or "stopped") return job;
            if (DateTime.UtcNow > until) throw new TimeoutException(job.ToString());
            await Task.Delay(100);
        }
    }

    /// <summary>The player rows the job posted. The co-leader import (ATLAS, Faction leader) is a separate post and is left out.</summary>
    private List<JsonElement> PostedPlayerRows() =>
        _f.TrackingApi.Requests.Where(r => r.Method == "POST" && r.PathAndQuery.EndsWith("/roster")).Select(r => JsonDocument.Parse(r.Body!).RootElement)
            .SelectMany(d => d.GetProperty("rows").EnumerateArray())
            .Where(r => r.GetProperty("callsign").GetString() != "ATLAS").ToList();

    [Fact]
    public async Task The_preview_counts_what_the_send_then_does_to_the_roster()
    {
        Guid g = _game.AddOwnedGame("My earlier game", new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        _game.AddMember(g, "kai@example.com", "OLD-KITE", "Soldier", "1st Platoon/1-2 Cobra");   // callsign differs: changed
        _game.AddMember(g, "larry@example.com", "LARRY", "Soldier", null);                        // same as Planning: unchanged
        _game.AddMember(g, "sam@example.com", "MAKO", "FactionLeader", "2nd Platoon");            // Tracking has him higher: kept
        _game.AddMember(g, "zed@example.com", "ZED", "Soldier");                                  // only in Tracking: left alone
        int before = _game.Roster(g).Count;

        JsonElement p = await _owner.Client.GetFromJsonAsync<JsonElement>(Route($"/games/{g}/merge"));
        // Planning sends dana, sam, kai, larry, and the co-leader ATLAS (#1269). dana and ATLAS are new; kai changed;
        // larry and sam (role kept) are already right.
        (p.GetProperty("added").GetInt32(), p.GetProperty("updated").GetInt32(), p.GetProperty("unchanged").GetInt32(),
         p.GetProperty("keptHigherRole").GetInt32(), p.GetProperty("onlyInTracking").GetInt32()).Should().Be((2, 1, 2, 1, 1));
        _game.Roster(g).Should().HaveCount(before, "a preview changes nothing");
        _f.TrackingApi.Requests.Should().NotContain(r => r.Method == "POST", "a preview only reads");

        (await SendIntoAsync(g)).GetProperty("state").GetString().Should().Be("done");

        // The counts match the result: that many people arrived, that many rows went, and the rest were not touched.
        _game.Roster(g).Count.Should().Be(before + p.GetProperty("added").GetInt32(), "the preview counts the co-leader the game step adds");
        PostedPlayerRows().Should().HaveCount(p.GetProperty("added").GetInt32() + p.GetProperty("updated").GetInt32() - 1, "minus ATLAS, whose row is posted apart");
        var roster = _game.Roster(g).ToDictionary(r => r.Email);
        roster["sam@example.com"].Role.Should().Be("FactionLeader", "Planning never lowers a role Tracking already gave");
        roster["kai@example.com"].Should().Be(("kai@example.com", "Soldier", "1st Platoon/1-2 Cobra"));
        roster["zed@example.com"].Role.Should().Be("Soldier");

        // The same preview after the send says there is nothing left to do.
        JsonElement after = await _owner.Client.GetFromJsonAsync<JsonElement>(Route($"/games/{g}/merge"));
        (after.GetProperty("added").GetInt32(), after.GetProperty("updated").GetInt32()).Should().Be((0, 0));
    }

    // #1269 (M3 of the M1c review): Tracking's import overwrites role, callsign and unit for an email it has.
    [Fact]
    public async Task A_co_leader_who_is_higher_in_the_owned_game_keeps_role_callsign_and_unit()
    {
        Guid g = _game.AddOwnedGame("My earlier game", new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        string atlas = _side.Atlas.Email.ToLowerInvariant();
        _game.AddMember(g, atlas, "FIELD-ATLAS", "Marshal", "1st Platoon");

        JsonElement p = await _owner.Client.GetFromJsonAsync<JsonElement>(Route($"/games/{g}/merge"));
        p.GetProperty("keptHigherRole").GetInt32().Should().BeGreaterThanOrEqualTo(1, "the preview shows the co-leader whose role is kept");
        p.GetProperty("onlyInTracking").GetInt32().Should().Be(0, "ATLAS is in the send, not only in Tracking");

        (await SendIntoAsync(g)).GetProperty("state").GetString().Should().Be("done");
        _game.Roster(g).Single(r => r.Email == atlas).Should().Be((atlas, "Marshal", "1st Platoon"), "the send did not lower the role or clear the unit");
        _game.CallsignOf(g, atlas).Should().Be("FIELD-ATLAS", "the send did not rename the co-leader");
    }

    [Fact]
    public async Task A_co_leader_who_is_lower_in_the_owned_game_is_raised_and_counted()
    {
        // Control for the test above: the same path still raises a co-leader who is below Faction leader.
        Guid g = _game.AddOwnedGame("My earlier game", new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        string atlas = _side.Atlas.Email.ToLowerInvariant();
        _game.AddMember(g, atlas, "OLD-ATLAS", "Soldier", "1st Platoon");

        JsonElement p = await _owner.Client.GetFromJsonAsync<JsonElement>(Route($"/games/{g}/merge"));
        p.GetProperty("updated").GetInt32().Should().BeGreaterThanOrEqualTo(1, "the co-leader change is in the preview");

        (await SendIntoAsync(g)).GetProperty("state").GetString().Should().Be("done");
        _game.Roster(g).Single(r => r.Email == atlas).Role.Should().Be("FactionLeader");
    }

    [Fact]
    public async Task The_owner_row_is_never_sent_even_when_Tracking_knows_the_owner_by_another_address()
    {
        Guid g = _game.AddOwnedGame("My earlier game", new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        // The owner signed in to Tracking with another address than Planning has. Planning's roster holds that address as a plain player.
        const string theirTrackingAddress = "baron.work@example.com";
        _game.ChangeOwnerRowEmail(g, theirTrackingAddress);
        await _f.AddRosterRowAsync(_planId, theirTrackingAddress, "Baron At Work", "BARON-W");

        JsonElement p = await _owner.Client.GetFromJsonAsync<JsonElement>(Route($"/games/{g}/merge"));
        p.GetProperty("ownerSkipped").GetInt32().Should().Be(1);

        (await SendIntoAsync(g)).GetProperty("state").GetString().Should().Be("done");
        _game.Roster(g).Single(r => r.Email == theirTrackingAddress).Role.Should().Be("FactionLeader", "the owner was not lowered to Soldier");
        PostedPlayerRows().Should().NotContain(r => r.GetProperty("email").GetString() == theirTrackingAddress);
    }

    [Fact]
    public async Task The_preview_is_for_staff_in_a_session_and_only_for_a_game_the_sender_owns()
    {
        Guid g = _game.AddOwnedGame("My earlier game", new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        (await _owner.Client.GetAsync(Route($"/games/{g}/merge"))).StatusCode.Should().Be(HttpStatusCode.OK);   // control: the same call works for the owner

        (Person player, _) = await _f.NewPlayerAsync(_planId);
        (await player.Client.GetAsync(Route($"/games/{g}/merge"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        HttpClient bot = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Claude", scope: "write"));
        HttpResponseMessage viaToken = await bot.GetAsync(Route($"/games/{g}/merge"));
        viaToken.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viaToken.ReasonAsync()).Should().Be("interactiveOnly");

        HttpResponseMessage notMine = await _owner.Client.GetAsync(Route($"/games/{Guid.NewGuid()}/merge"));
        notMine.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await notMine.ReasonAsync()).Should().Be("notYourGame");
    }
}
