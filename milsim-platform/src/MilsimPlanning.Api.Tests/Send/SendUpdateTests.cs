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
/// "Send changes" for players (#1065), through HTTP, against a real first send and the fake Tracking game.
///
/// <para>THE QUESTIONS. Does a role change keep a move a marshal made in the field? Is a move that clashes with
/// a field move held until a leader chooses, and does each choice do what it says? Does a removal revoke, and does
/// nothing ever put a revoked player back? Does an update move the saved baseline only for what it sent? Who may
/// ask, and does the send lock stop a second update?</para>
///
/// <para>The fake brings a revoked member back when it is imported, as the worst case, so a test that sends a
/// revoked player's row goes red.</para>
/// </summary>
public class SendUpdateTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private FakeTrackingGame _game = null!;
    private Person _owner = null!;
    private Guid _planId;
    private ReadySide _side = null!;
    private Guid _eventId;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Send:Enabled"] = "true" });
        _game = new FakeTrackingGame();
        _f.TrackingApi.Game = _game;
        (_owner, _planId) = await _f.NewPlanAsync();
        _game.OwnerEmail = _owner.Email.ToLowerInvariant();
        _side = await SendFixture.ReadyAsync(_f, _owner, _planId);
        await WaitAsync(() => _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/send", new { }));
        _eventId = _game.GameIds().Single();
    }

    public async Task DisposeAsync() => await SendFixture.DisposeSettledAsync(_f);

    private string Api(string tail) => $"api/plans/{_planId}/send/{tail}";

    /// <summary>Starts a job and waits for it to end. Returns the job's final state word.</summary>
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

    /// <summary>The app's clock is fixed in tests, so each job is made a minute later: "the latest finished job" is the one that ran last.</summary>
    private async Task<string> UpdateAsync(object[] keys, object? choices = null, Person? who = null)
    {
        _f.Clock.Advance(TimeSpan.FromMinutes(1));
        return await WaitAsync(() => (who ?? _owner).Client.PostAsJsonAsync(Api("update"), new { keys, choices = choices ?? new { } }));
    }

    private async Task<JsonElement> ChangesAsync()
    {
        HttpResponseMessage res = await _owner.Client.GetAsync(Api("changes"));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return await res.JsonAsync();
    }

    private async Task<string[]> KeysAsync() => [.. (await ChangesAsync()).GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("key").GetString()!)];

    private async Task PlanningAsync(string email, Action<EventPlayer> change) =>
        await _f.DbAsync(async db => { change(await db.EventPlayers.SingleAsync(x => x.FactionPlanId == _planId && x.Email == email)); await db.SaveChangesAsync(); return 0; });

    [Fact]
    public async Task A_role_change_after_a_field_move_keeps_the_move()
    {
        string dana = _side.Dana.Email.ToLowerInvariant();
        // The control: Tracking has her where the send put her, as a squad leader.
        _game.MemberOf(_eventId, dana)!.Value.Should().Be(("VIPER", "1st Platoon/1-1 Viper", "SquadLeader", false));

        _game.MoveMember(_eventId, dana, "2nd Platoon");                                  // a marshal moves her in the field
        await PlanningAsync(dana, p => p.UnitRole = UnitRole.PlatoonLeader);              // the leader promotes her in Planning
        (await KeysAsync()).Should().Contain($"role:{dana}").And.NotContain($"move:{dana}", "Planning did not move her");

        (await UpdateAsync([$"role:{dana}"])).Should().Be("done");

        var now = _game.MemberOf(_eventId, dana)!.Value;
        now.Role.Should().Be("PlatoonLeader", "the role change was sent");
        now.Unit.Should().Be("2nd Platoon", "the field move was kept: the row carried Tracking's unit");
        now.Callsign.Should().Be("VIPER");
        (await KeysAsync()).Should().NotContain($"role:{dana}", "what was sent leaves the list");
    }

    /// <summary>
    /// #1287 B1. The real field-move route sets only the unit id, so the roster shows the OLD text beside the NEW id.
    /// The fake used to change both together, and that hid the gap. These tests use the real behavior.
    /// </summary>
    [Fact]
    public async Task A_field_move_that_changes_only_the_unit_id_is_still_a_conflict_and_is_never_overwritten()
    {
        string kai = "kai@example.com";
        await PlanningAsync(kai, p => { p.SquadId = null; p.PlatoonId = _side.SecondPlatoon; });
        string stale = _game.UnitTextOf(_eventId, kai)!;

        _game.MoveMember(_eventId, kai, "1st Platoon/1-1 Viper");
        _game.UnitTextOf(_eventId, kai).Should().Be(stale, "the real route leaves the text alone: this is the gap B1 found");

        JsonElement review = await (await _owner.Client.GetAsync(Api("changes/review"))).JsonAsync();
        review.GetProperty("conflicts").EnumerateArray().Single().GetProperty("trackingUnit").GetString().Should().Be("1st Platoon/1-1 Viper");

        (await UpdateAsync([$"move:{kai}"])).Should().Be("done");   // no choice made
        _game.MemberOf(_eventId, kai)!.Value.Unit.Should().Be("1st Platoon/1-1 Viper", "no choice was made, so the field move stays");
    }

    [Fact]
    public async Task Control_a_Tracking_that_changes_text_and_id_together_gives_the_same_answer()
    {
        string kai = "kai@example.com";
        await PlanningAsync(kai, p => { p.SquadId = null; p.PlatoonId = _side.SecondPlatoon; });
        _game.MoveMemberTextAndId(_eventId, kai, "1st Platoon/1-1 Viper");
        JsonElement review = await (await _owner.Client.GetAsync(Api("changes/review"))).JsonAsync();
        review.GetProperty("conflicts").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task A_move_that_clashes_with_a_field_move_is_shown_and_held_until_a_leader_chooses()
    {
        string kai = "kai@example.com";
        await PlanningAsync(kai, p => { p.SquadId = null; p.PlatoonId = _side.SecondPlatoon; });   // Planning: 2nd Platoon
        // The control: no field move yet, so there is nothing to choose.
        JsonElement none = await (await _owner.Client.GetAsync(Api("changes/review"))).JsonAsync();
        none.GetProperty("available").GetBoolean().Should().BeTrue();
        none.GetProperty("conflicts").GetArrayLength().Should().Be(0);

        _game.MoveMember(_eventId, kai, "1st Platoon/1-1 Viper");                          // the field: Viper
        JsonElement review = await (await _owner.Client.GetAsync(Api("changes/review"))).JsonAsync();
        JsonElement c = review.GetProperty("conflicts").EnumerateArray().Single();
        c.GetProperty("key").GetString().Should().Be($"move:{kai}");
        c.GetProperty("title").GetString().Should().Be("KITE: you put them in 2nd Platoon; in Tracking they are in 1-1 Viper");
        c.GetProperty("trackingUnit").GetString().Should().Be("1st Platoon/1-1 Viper");
        c.GetProperty("planningUnit").GetString().Should().Be("2nd Platoon");

        // No choice: nothing is written, the field move wins, and the move stays on the list.
        (await UpdateAsync([$"move:{kai}"])).Should().Be("done");
        _game.MemberOf(_eventId, kai)!.Value.Unit.Should().Be("1st Platoon/1-1 Viper");
        (await KeysAsync()).Should().Contain($"move:{kai}");

        // "Planning": the player goes where Planning has them.
        (await UpdateAsync([$"move:{kai}"], new Dictionary<string, string> { [$"move:{kai}"] = "planning" })).Should().Be("done");
        _game.MemberOf(_eventId, kai)!.Value.Unit.Should().Be("2nd Platoon");
        (await KeysAsync()).Should().NotContain($"move:{kai}");
    }

    [Fact]
    public async Task Keep_Tracking_writes_nothing_and_ends_the_conflict()
    {
        string kai = "kai@example.com";
        await PlanningAsync(kai, p => { p.SquadId = null; p.PlatoonId = _side.SecondPlatoon; });
        _game.MoveMember(_eventId, kai, "1st Platoon/1-1 Viper");
        int imports = _game.ImportCalls;

        (await UpdateAsync([$"move:{kai}"], new Dictionary<string, string> { [$"move:{kai}"] = "tracking" })).Should().Be("done");

        _game.MemberOf(_eventId, kai)!.Value.Unit.Should().Be("1st Platoon/1-1 Viper");
        _game.ImportCalls.Should().Be(imports, "keeping Tracking's move sends no row");
        (await KeysAsync()).Should().NotContain($"move:{kai}", "the leader settled it");
        JsonElement review = await (await _owner.Client.GetAsync(Api("changes/review"))).JsonAsync();
        review.GetProperty("conflicts").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task A_move_nobody_made_in_the_field_goes_without_a_choice()
    {
        string kai = "kai@example.com";
        await PlanningAsync(kai, p => { p.SquadId = null; p.PlatoonId = _side.SecondPlatoon; });
        (await UpdateAsync([$"move:{kai}"])).Should().Be("done");
        _game.MemberOf(_eventId, kai)!.Value.Unit.Should().Be("2nd Platoon");
    }

    [Fact]
    public async Task A_removal_revokes_and_a_later_add_brings_the_player_back_by_unrevoke()
    {
        string sam = "sam@example.com";
        _game.MemberOf(_eventId, sam)!.Value.Revoked.Should().BeFalse("the control: sam is in the game");
        await PlanningAsync(sam, p => p.Status = RosterStatus.Lapsed);

        (await UpdateAsync([$"remove:{sam}"])).Should().Be("done");
        _game.MemberOf(_eventId, sam)!.Value.Revoked.Should().BeTrue("a removal is a revoke");
        (await KeysAsync()).Should().NotContain($"remove:{sam}");

        // Planning puts sam back on the roster. The list says "can be added back by a leader" (#1291): the job must do it.
        await PlanningAsync(sam, p => p.Status = RosterStatus.OnTheSide);
        (await KeysAsync()).Should().Contain($"add:{sam}");
        (await UpdateAsync([$"add:{sam}"])).Should().Be("done");
        _game.MemberOf(_eventId, sam)!.Value.Revoked.Should().BeFalse("a leader put them back, so Tracking takes the removal back");
        _f.TrackingApi.Requests.Should().Contain(r => r.Method == "POST" && r.PathAndQuery.EndsWith("/unrevoke"), "the route is called, not left to the import");
        (await KeysAsync()).Should().NotContain($"add:{sam}", "it was sent, so the row clears");
    }

    [Fact]
    public async Task A_ticked_add_for_a_player_a_marshal_removed_in_Tracking_sends_nothing_and_says_why()
    {
        // The control is A_removal_revokes_and_a_later_add_brings_the_player_back_by_unrevoke: there Planning sent the removal.
        // Here a marshal revokes sam in Tracking first. Planning then removes sam, which Tracking already agrees with, so the
        // removal is NOT Planning's. Putting sam back must not undo the marshal.
        string sam = "sam@example.com";
        _game.RevokeMember(_eventId, sam);
        await PlanningAsync(sam, p => p.Status = RosterStatus.Lapsed);
        (await UpdateAsync([$"remove:{sam}"])).Should().Be("done");
        await PlanningAsync(sam, p => p.Status = RosterStatus.OnTheSide);
        (await KeysAsync()).Should().Contain($"add:{sam}");
        int imports = _game.ImportCalls;

        (await UpdateAsync([$"add:{sam}"])).Should().Be("done");

        _game.MemberOf(_eventId, sam)!.Value.Revoked.Should().BeTrue("a field removal outranks a leader's tick");
        _game.ImportCalls.Should().Be(imports);
        _f.TrackingApi.Requests.Should().NotContain(r => r.PathAndQuery.EndsWith("/unrevoke"));
        (await KeysAsync()).Should().Contain($"add:{sam}", "nothing was sent, so the row stays");
        string job = await (await _owner.Client.GetAsync($"api/plans/{_planId}/send")).Content.ReadAsStringAsync();
        job.Should().Contain("Removed in Tracking by a marshal. Restore them in Tracking.");
    }

    [Fact]
    public async Task A_callsign_change_for_a_player_a_marshal_removed_never_unrevokes()
    {
        // The control for the test above: only a ticked ADD un-revokes. A marshal removed sam in Tracking; a callsign change must not bring them back.
        string sam = "sam@example.com";
        _game.RevokeMember(_eventId, sam);
        await PlanningAsync(sam, p => p.Callsign = "SAM2");
        int imports = _game.ImportCalls;
        (await UpdateAsync([$"callsign:{sam}"])).Should().Be("done");
        _game.MemberOf(_eventId, sam)!.Value.Revoked.Should().BeTrue();
        _game.ImportCalls.Should().Be(imports);
        _f.TrackingApi.Requests.Should().NotContain(r => r.PathAndQuery.EndsWith("/unrevoke"));
    }

    [Fact]
    public async Task An_added_player_goes_in_and_an_unticked_change_waits()
    {
        await PlanningAsync("larry@example.com", p => p.Callsign = "LARRY2");   // a callsign change we will not tick
        Guid newcomer = await _f.AddRosterRowAsync(_planId, "newbie@example.com", "New Person", "NEWBIE");
        await _f.DbAsync(async db => { (await db.EventPlayers.SingleAsync(x => x.Id == newcomer)).PlatoonId = _side.SecondPlatoon; await db.SaveChangesAsync(); return 0; });

        (await UpdateAsync(["add:newbie@example.com"])).Should().Be("done");

        _game.MemberOf(_eventId, "newbie@example.com")!.Value.Should().Be(("NEWBIE", "2nd Platoon", "Soldier", false));
        _game.MemberOf(_eventId, "larry@example.com")!.Value.Callsign.Should().Be("LARRY", "unticked changes wait for the next update");
        (await KeysAsync()).Should().Equal("callsign:larry@example.com");
    }

    [Fact]
    public async Task An_update_moves_the_baseline_only_for_what_it_sent()
    {
        string rally = $"{{\"icon\":\"Rally\",\"color\":{0x22c55e},\"latE7\":302510000,\"lonE7\":-977510000,\"radiusM\":0,\"objective\":false,\"name\":\"Water point\",\"audience\":{{\"scope\":\"Faction\"}}}}";
        (await _owner.Client.PostAsync($"api/plans/{_planId}/map/pois", new StringContent(rally, System.Text.Encoding.UTF8, "application/json"))).EnsureSuccessStatusCode();
        await PlanningAsync("larry@example.com", p => p.Callsign = "LARRY2");

        (await UpdateAsync(["callsign:larry@example.com"])).Should().Be("done");

        string[] keys = await KeysAsync();
        keys.Should().ContainSingle(k => k.StartsWith("point:"), "the map change was not sent, so the list still has it");
        keys.Should().NotContain("callsign:larry@example.com");
        _game.PointNames(_eventId).Should().NotContain("Water point", "an update of players does not send the map");
    }

    [Fact]
    public async Task Only_staff_may_review_or_send_and_a_plain_player_cannot_see_the_roster_in_Tracking()
    {
        await PlanningAsync("larry@example.com", p => p.Callsign = "LARRY2");
        var body = new { keys = new[] { "callsign:larry@example.com" }, choices = new { } };
        foreach (Person who in new[] { _side.Dana, await _f.PersonAsync() })
        {
            (await who.Client.GetAsync(Api("changes/review"))).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
            (await who.Client.PostAsJsonAsync(Api("update"), body)).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        }
        (await _f.ClientWith(null).GetAsync(Api("changes/review"))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _game.MemberOf(_eventId, "larry@example.com")!.Value.Callsign.Should().Be("LARRY", "nothing was sent");

        // The control: a co-leader reads the review and sends.
        (await _side.Atlas.Client.GetAsync(Api("changes/review"))).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_second_update_cannot_start_while_a_send_holds_the_lock()
    {
        await PlanningAsync("larry@example.com", p => p.Callsign = "LARRY2");
        await _f.DbAsync(async db =>
        {
            db.SendJobs.Add(new SendJob { FactionPlanId = _planId, SenderAccountId = _owner.Id, State = SendJobState.Stopped, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            return 0;
        });
        HttpResponseMessage res = await _side.Atlas.Client.PostAsJsonAsync(Api("update"), new { keys = new[] { "callsign:larry@example.com" }, choices = new { } });
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        _game.MemberOf(_eventId, "larry@example.com")!.Value.Callsign.Should().Be("LARRY");
    }

    [Fact]
    public async Task Only_changes_to_players_that_are_on_the_list_can_be_sent()
    {
        await PlanningAsync("larry@example.com", p => p.Callsign = "LARRY2");

        async Task<HttpResponseMessage> Post(params string[] keys) => await _owner.Client.PostAsJsonAsync(Api("update"), new { keys, choices = new { } });
        (await Post()).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Post("callsign:nobody@example.com")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Post("start")).StatusCode.Should().Be(HttpStatusCode.Conflict, "the start did not move, so it is not on the list (#1066 sends it when it has)");
        (await _owner.Client.PostAsJsonAsync(Api("update"), new { keys = new[] { "callsign:larry@example.com" }, choices = new Dictionary<string, string> { ["callsign:larry@example.com"] = "planning" } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "a choice belongs to a move");
        _game.MemberOf(_eventId, "larry@example.com")!.Value.Callsign.Should().Be("LARRY");
    }

    // ── A stopped or failing update (#1290: M8, M9, M10) ───────────────────────────────────────

    /// <summary>Stops an update on its roster part, run by <paramref name="who"/>, and returns once it has stopped.</summary>
    private async Task<JsonElement> StopAnUpdateAsync(Person who)
    {
        await PlanningAsync("larry@example.com", p => p.Callsign = "LARRY2");
        _game.Inject("POST roster", 0, Fault.Error500, times: 99);
        (await UpdateAsync(["callsign:larry@example.com"], who: who)).Should().Be("stopped");
        return await (await who.Client.GetAsync($"api/plans/{_planId}/send")).JsonAsync();
    }

    [Fact]
    public async Task A_stopped_update_says_it_is_an_update_so_the_page_does_not_use_first_send_words()
    {
        JsonElement job = await StopAnUpdateAsync(_owner);
        job.GetProperty("kind").GetString().Should().Be("update");

        // Control: the first send of a side is still a send.
        using var other = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Send:Enabled"] = "true" });
        var game = new FakeTrackingGame();
        other.TrackingApi.Game = game;
        (Person owner2, Guid plan2) = await other.NewPlanAsync();
        game.OwnerEmail = owner2.Email.ToLowerInvariant();
        await SendFixture.ReadyAsync(other, owner2, plan2);
        game.Inject("POST units", 0, Fault.Error500, times: 99);
        (await owner2.Client.PostAsJsonAsync($"api/plans/{plan2}/send", new { })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        JsonElement first = default;
        for (int i = 0; i < 300; i++)
        {
            first = await (await owner2.Client.GetAsync($"api/plans/{plan2}/send")).JsonAsync();
            if (first.GetProperty("state").GetString() == "stopped") break;
            await Task.Delay(100);
        }
        first.GetProperty("kind").GetString().Should().Be("send");
        first.GetProperty("canDrop").GetBoolean().Should().BeFalse("a first send is not dropped here");
    }

    [Fact]
    public async Task A_stopped_update_can_be_dropped_by_its_sender_or_the_owner_and_the_lock_is_free_after()
    {
        JsonElement job = await StopAnUpdateAsync(_side.Atlas);
        job.GetProperty("canDrop").GetBoolean().Should().BeTrue("the sender may drop it");
        (await (await _owner.Client.GetAsync($"api/plans/{_planId}/send")).JsonAsync()).GetProperty("canDrop").GetBoolean().Should().BeTrue("the owner may drop it");

        // Control: another co-leader may neither see the button nor use the route, and the lock holds.
        Person other = await _f.NewCoLeaderAsync(_planId);
        (await (await other.Client.GetAsync($"api/plans/{_planId}/send")).JsonAsync()).GetProperty("canDrop").GetBoolean().Should().BeFalse();
        (await other.Client.DeleteAsync(Api("update"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == _planId && j.State == SendJobState.Stopped))).Should().Be(1);

        // A plain player and a stranger get nothing.
        (Person player, _) = await _f.NewPlayerAsync(_planId, "Pat", "PAT");
        (await player.Client.DeleteAsync(Api("update"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await _owner.Client.DeleteAsync(Api("update"))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == _planId && j.Kind == SendJobKinds.Update))).Should().Be(0);
        (await _owner.Client.DeleteAsync(Api("update"))).StatusCode.Should().Be(HttpStatusCode.Conflict, "nothing is left to drop");

        // The lock is free, and the change is still on the list, because the baseline did not move.
        (await KeysAsync()).Should().Contain("callsign:larry@example.com");
        _game.ClearFaults();
        (await UpdateAsync(["callsign:larry@example.com"])).Should().Be("done");
        _game.MemberOf(_eventId, "larry@example.com")!.Value.Callsign.Should().Be("LARRY2");
    }

    [Fact]
    public async Task The_review_answers_with_a_note_when_Tracking_cannot_be_read_not_a_503()
    {
        await PlanningAsync("kai@example.com", p => { p.SquadId = null; p.PlatoonId = _side.SecondPlatoon; });
        // Control: with Tracking up there is a review.
        (await _owner.Client.GetAsync(Api("changes/review"))).StatusCode.Should().Be(HttpStatusCode.OK);

        _game.Inject("GET roster", 0, Fault.Error500, times: 99);   // a 5xx is TrackingUnavailableException, not a refusal
        HttpResponseMessage res = await _owner.Client.GetAsync(Api("changes/review"));
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        JsonElement review = await res.JsonAsync();
        review.GetProperty("available").GetBoolean().Should().BeFalse();
        review.GetProperty("reason").GetString().Should().Contain("Tracking did not answer");
    }
}
