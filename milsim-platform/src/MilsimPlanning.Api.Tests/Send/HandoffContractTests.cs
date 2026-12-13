using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Files;
using MilsimPlanning.Api.Send;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// The G09 handoff contract (#1059): the 21 rows of design/2026-12/boards/g09, each checked by READING
/// the game back through Tracking's own GET routes (<c>/events/mine</c>, <c>/events/{id}</c>, <c>/units</c>,
/// <c>/roster</c>, <c>/ao-config</c>, <c>/pois?asMember=</c>, <c>/zones</c>, <c>/join-codes</c>) and not
/// through the job's own report of what it did. NOTHING HERE REACHES A REAL TRACKING: the GETs are
/// answered by <see cref="FakeTrackingGame"/>, which keeps Tracking's rules.
///
/// <para>WHY A TABLE. A row nobody tests is a row that drifts. <see cref="Rows"/> names every row once and
/// says which test checks it, or which open issue builds the part that is not there yet. A guard test
/// fails when a row is missing, so a new row cannot be added to the board and forgotten.</para>
///
/// <para>EVERY ROW HAS A TEST. Rows 2 and 18 were "NEW WORK" in Tracking (T2, T3). Tracking now returns the end, the
/// zone and the link back on the game's detail, so they are read back here like the rest. Their controls send with an
/// older Tracking's /meta and read back nothing. What a machine cannot check (the 1.0.2, 1.0.3 and 1.0.4 apps on real
/// phones) is listed in the #1059 pull request.</para>
/// </summary>
public class HandoffContractTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    /// <summary>Row number → (what the row is, where it is checked). A name starting "#" is an open issue.</summary>
    public static readonly (int Row, string Name, string CheckedBy)[] Rows =
    [
        (1, "Faction plan (one side)", nameof(Row01_the_game_exists_and_the_sender_owns_it_as_FactionLeader)),
        (2, "End time, time zone", nameof(Row02_the_end_and_the_zone_read_back_on_the_game_when_Tracking_lists_the_feature) + " and " + nameof(Row02_an_older_Tracking_holds_no_end_and_no_zone)),
        (3, "Co-leaders", nameof(Row03_a_confirmed_co_leader_is_FactionLeader_and_an_unconfirmed_one_stops_the_send)),
        (4, "Platoons, squads", nameof(Row04_units_are_platoons_and_squads_with_squads_under_their_platoon)),
        (5, "Roster: callsign, unit, role", nameof(Row05_every_sent_player_has_callsign_unit_and_role_and_nobody_else_is_there)),
        (6, "AO, grid, base layer", nameof(Row06_the_AO_boundary_grid_and_base_layer_read_back) + " and " + nameof(Row06_an_event_map_base_layer_reads_back_as_an_https_XYZ_template)),
        (7, "Points, zones", nameof(Row07_each_member_reads_only_the_points_meant_for_them_and_no_leaders_only_item_exists)),
        (8, "Briefing sections, nets, files", nameof(Row08_a_briefing_version_holds_what_a_player_may_read_and_never_a_co_leaders_section)),
        (9, "Download reminder", nameof(Row09_one_first_order_exists_and_a_second_run_adds_none)),
        (10, "Player email", nameof(Row10_each_sent_player_is_mailed_once_and_Tracking_holds_no_extra_member)),
        (11, "Walk-ups", nameof(Row11_one_invite_code_has_roster_plus_ten_percent_and_expires_a_day_after_start)),
        (12, "Move a player after sending", nameof(Row12_a_move_made_in_Planning_reads_back_as_the_players_new_unit)),
        (13, "Role change after sending", nameof(Row13_a_role_change_reads_back_and_keeps_the_unit_a_marshal_set_in_the_field)),
        (14, "Remove a player after sending", nameof(Row14_a_removal_reads_back_as_revoked_and_the_row_stays)),
        (15, "Start moved", nameof(Row15_a_moved_start_reads_back_on_the_game_and_on_the_walk_up_code)),
        (16, "Unit rename", nameof(Row16_a_rename_reads_back_as_the_same_unit_with_the_new_name)),
        (17, "Game-day view (G05)", nameof(Row17_game_day_counts_are_the_check_ins_Tracking_holds_and_none_show_before_game_day)),
        (18, "Link back to the plan", nameof(Row18_the_game_holds_the_link_back_to_the_plan_when_Tracking_lists_the_feature) + " and " + nameof(Row18_an_older_Tracking_holds_no_link_back)),
        (19, "Withdraw", nameof(Row19_withdraw_ends_the_game_and_Tracking_reads_it_back_as_Ended)),
        (20, "Scheduled sends", nameof(Row20_the_send_runs_with_the_senders_own_token_and_never_the_session)),
        (21, "Send into a game you own", nameof(Row21_sending_into_an_owned_game_reads_back_as_the_same_game_and_a_foreign_game_is_refused)
            + " and " + nameof(Row21_an_owned_game_takes_the_plans_start_end_and_zone) + " and " + nameof(Row21_an_owned_game_on_an_older_Tracking_takes_the_start_and_no_end)),
    ];

    private const string PlanningBase = "https://blufor.hexception.com/plan";
    private PlanningApiFactory _f = null!;
    private FakeTrackingGame _game = null!;
    private Person _owner = null!;
    private Guid _planId;
    private ReadySide _side = null!;

    public async Task InitializeAsync()
    {
        // The deployed address (deploy/wolf-prime/compose.yml). Tracking accepts a link back only under it (row 18).
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Send:Enabled"] = "true", ["Planning:PublicBaseUrl"] = PlanningBase });
        _game = new FakeTrackingGame();
        _f.TrackingApi.Game = _game;
        (_owner, _planId) = await _f.NewPlanAsync();
        _game.OwnerEmail = _owner.Email.ToLowerInvariant();
        _side = await SendFixture.ReadyAsync(_f, _owner, _planId);
    }

    public async Task DisposeAsync() => await SendFixture.DisposeSettledAsync(_f);

    // ── helpers: send, then read ONLY through Tracking's GET routes ─────────────────────────────

    private async Task SendAndWaitAsync(object? body = null)
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/send", body ?? new { });
        res.StatusCode.Should().Be(HttpStatusCode.Accepted, await res.Content.ReadAsStringAsync());
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            JsonElement job = await (await _owner.Client.GetAsync($"api/plans/{_planId}/send")).JsonAsync();
            string state = job.GetProperty("state").GetString()!;
            if (state is "done" or "stopped") { state.Should().Be("done", job.ToString()); return; }
            if (DateTime.UtcNow > until) throw new TimeoutException(job.ToString());
            await Task.Delay(100);
        }
    }

    /// <summary>One GET on Tracking's own route. Fails the test on anything but 200, so an empty read cannot pass.</summary>
    private JsonElement Get(string path)
    {
        HttpResponseMessage r = _game.Handle("GET", path, "");
        r.StatusCode.Should().Be(HttpStatusCode.OK, $"GET {path}");
        return JsonDocument.Parse(r.Content.ReadAsStringAsync().Result).RootElement.Clone();
    }

    /// <summary>Send an update of the ticked changes and wait. The app's clock is fixed in tests, so each job is a minute later.</summary>
    private async Task UpdateAsync(params string[] keys)
    {
        _f.Clock.Advance(TimeSpan.FromMinutes(1));
        await SendAndWaitAt($"api/plans/{_planId}/send/update", new { keys, choices = new { } });
    }

    private async Task SendAndWaitAt(string url, object body)
    {
        (await _owner.Client.PostAsJsonAsync(url, body)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            JsonElement job = await (await _owner.Client.GetAsync($"api/plans/{_planId}/send")).JsonAsync();
            string state = job.GetProperty("state").GetString()!;
            if (state is "done" or "stopped") { state.Should().Be("done", job.ToString()); return; }
            if (DateTime.UtcNow > until) throw new TimeoutException(job.ToString());
            await Task.Delay(100);
        }
    }

    private Task PlayerAsync(string email, Action<EventPlayer> change) =>
        _f.DbAsync(async db => { change(await db.EventPlayers.SingleAsync(x => x.FactionPlanId == _planId && x.Email == email)); await db.SaveChangesAsync(); return 0; });

    private Guid TheGame() => _game.GameIds().Should().ContainSingle().Subject;

    private record Seen(int Wire, string Email, string Callsign, string? Unit, string Role, bool Revoked);

    private List<Seen> RosterRead(Guid id) => Get($"/events/{id}/roster").EnumerateArray().Select(m => new Seen(
        m.GetProperty("wireId").GetInt32(), m.GetProperty("email").GetString()!, m.GetProperty("callsign").GetString()!,
        m.GetProperty("unit").ValueKind == JsonValueKind.String ? m.GetProperty("unit").GetString() : null,
        m.GetProperty("role").GetString()!, m.GetProperty("revoked").GetBoolean())).ToList();

    private IReadOnlyList<string> PointsSeenBy(Guid id, string email)
    {
        Seen who = RosterRead(id).Single(m => m.Email == email.ToLowerInvariant());
        return Get($"/events/{id}/pois?asMember={who.Wire}").GetProperty("pois").EnumerateArray().Select(p => p.GetProperty("name").GetString()!).ToList();
    }

    // ── the table guard ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_table_names_all_21_rows_once_and_each_names_a_test_or_an_open_issue()
    {
        Rows.Select(r => r.Row).Should().Equal(Enumerable.Range(1, 21), "the board has 21 rows");
        Rows.Should().OnlyContain(r => r.CheckedBy.Length > 0 && r.Name.Length > 0);

        // A row that names a test names one that is really here: a renamed test cannot leave a dead entry.
        var methods = typeof(HandoffContractTests).GetMethods().Select(m => m.Name).ToHashSet();
        foreach (var (row, _, by) in Rows.Where(r => r.CheckedBy.StartsWith("Row", StringComparison.Ordinal)))
            foreach (string name in by.Split(" and "))
                methods.Should().Contain(name, $"row {row}");
        Rows.Should().OnlyContain(r => r.CheckedBy.StartsWith("Row", StringComparison.Ordinal), "every row is checked by a test (#1059)");
    }

    // ── rows ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Row01_the_game_exists_and_the_sender_owns_it_as_FactionLeader()
    {
        await SendAndWaitAsync();
        Guid id = TheGame();

        JsonElement mine = Get("/events/mine");
        JsonElement g = mine.EnumerateArray().Should().ContainSingle().Subject;
        g.GetProperty("id").GetGuid().Should().Be(id);
        (g.GetProperty("ownerIsMe").GetBoolean(), g.GetProperty("role").GetString()).Should().Be((true, "FactionLeader"));

        JsonElement detail = Get($"/events/{id}");
        detail.GetProperty("name").GetString().Should().Be("OP: KESTREL RIDGE · Raven");
        // Saturday 09:00 in Chicago in December is 15:00 UTC: Tracking holds one instant.
        detail.GetProperty("startsAt").GetDateTimeOffset().Should().Be(new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero));
        RosterRead(id).Should().Contain(m => m.Email == _owner.Email.ToLowerInvariant() && m.Role == "FactionLeader");
    }

    /// <summary>Send with this /meta. An older Tracking lists fewer features; Planning then leaves those fields off the wire.</summary>
    private void TrackingLists(params string[] extra) =>
        _f.TrackingApi.On("GET meta", 200, JsonSerializer.Serialize(new { apiVersion = "1.0.4", features = new[] { "me", "joinCodes.kind" }.Concat(extra) }));

    [Fact]
    public async Task Row02_the_end_and_the_zone_read_back_on_the_game_when_Tracking_lists_the_feature()
    {
        TrackingLists(TrackingFeatures.EndsAtTimeZone);
        await SendAndWaitAsync();

        JsonElement g = Get($"/events/{TheGame()}");
        // The plan ends Sun 13 Dec 13:00 in Chicago (UTC-6 in December): 19:00 UTC.
        g.GetProperty("endsAt").GetDateTimeOffset().Should().Be(new DateTimeOffset(2026, 12, 13, 19, 0, 0, TimeSpan.Zero));
        g.GetProperty("timeZone").GetString().Should().Be("America/Chicago");
    }

    [Fact]
    public async Task Row02_an_older_Tracking_holds_no_end_and_no_zone()
    {
        // The control for the test above: the same plan, sent to a Tracking whose /meta lacks T2.
        TrackingLists();
        await SendAndWaitAsync();

        JsonElement g = Get($"/events/{TheGame()}");
        g.GetProperty("endsAt").ValueKind.Should().Be(JsonValueKind.Null);
        g.GetProperty("timeZone").ValueKind.Should().Be(JsonValueKind.Null);
        g.GetProperty("startsAt").GetDateTimeOffset().Should().Be(new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero), "the start still goes");
    }

    [Fact]
    public async Task Row03_a_confirmed_co_leader_is_FactionLeader_and_an_unconfirmed_one_stops_the_send()
    {
        // Control: a co-leader whose email nobody confirmed. Planning refuses to send while one exists, so
        // no unconfirmed address can gain a role in Tracking (B2). Without this, "confirmed only" is untested.
        Person unconfirmed = await _f.NewCoLeaderAsync(_planId);
        HttpResponseMessage refused = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/send", new { });
        refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await refused.ReasonAsync()).Should().Be("notReady");
        _game.GameIds().Should().BeEmpty("nothing was sent");

        await _f.ConfirmEmailAsync(unconfirmed.Client, unconfirmed.Email);
        await SendAndWaitAsync();
        List<Seen> roster = RosterRead(TheGame());
        roster.Single(m => m.Email == _side.Atlas.Email.ToLowerInvariant()).Role.Should().Be("FactionLeader");
        roster.Single(m => m.Email == unconfirmed.Email.ToLowerInvariant()).Role.Should().Be("FactionLeader");
        // A rostered PLATOON leader whose email is not confirmed goes in as Soldier (row 5 checks Sam).
        roster.Count(m => m.Role == "FactionLeader").Should().Be(3, "the sender and two confirmed co-leaders");
    }

    [Fact]
    public async Task Row04_units_are_platoons_and_squads_with_squads_under_their_platoon()
    {
        await SendAndWaitAsync();
        var units = Get($"/events/{TheGame()}/units").EnumerateArray().ToList();
        units.Should().HaveCount(5);

        int Wire(string name) => units.Single(u => u.GetProperty("name").GetString() == name).GetProperty("wireId").GetInt32();
        units.Where(u => u.GetProperty("kind").GetString() == "Platoon").Select(u => u.GetProperty("name").GetString())
            .Should().BeEquivalentTo("1st Platoon", "2nd Platoon", "3rd Platoon");
        foreach (string squad in new[] { "1-1 Viper", "1-2 Cobra" })
        {
            JsonElement u = units.Single(x => x.GetProperty("name").GetString() == squad);
            u.GetProperty("kind").GetString().Should().Be("Squad");
            u.GetProperty("parentUnitWireId").GetInt32().Should().Be(Wire("1st Platoon"));
        }
        units.Single(u => u.GetProperty("name").GetString() == "3rd Platoon").GetProperty("kind").GetString().Should().Be("Platoon", "an empty platoon is still a unit");
    }

    [Fact]
    public async Task Row05_every_sent_player_has_callsign_unit_and_role_and_nobody_else_is_there()
    {
        await SendAndWaitAsync();
        List<Seen> roster = RosterRead(TheGame());
        roster.Should().HaveCount(6, "the owner, Atlas and four players: an empty read would pass every line below");

        Seen dana = roster.Single(m => m.Email == _side.Dana.Email.ToLowerInvariant());
        (dana.Callsign, dana.Unit, dana.Role).Should().Be(("VIPER", "1st Platoon/1-1 Viper", "SquadLeader"));
        Seen sam = roster.Single(m => m.Email == "sam@example.com");
        (sam.Callsign, sam.Unit, sam.Role).Should().Be(("MAKO", "2nd Platoon", "Soldier"), "Sam's email is not confirmed");
        roster.Single(m => m.Email == "larry@example.com").Unit.Should().BeNull();

        // The caveat on the board: a unit label over 32 characters fails the whole import in Tracking.
        roster.Where(m => m.Unit is not null).Should().OnlyContain(m => m.Unit!.Length <= 32);
        roster.Should().OnlyContain(m => m.Callsign.Length > 0 && m.Callsign.Length <= 32 && !m.Callsign.Contains('@'));

        // Never sent: an unclaimed place (no email), a waitlisted person.
        roster.Select(m => m.Email).Should().NotContain("w@example.com").And.NotContain(e => e.Length == 0);
        roster.Select(m => m.Callsign).Should().NotContain("WAIT").And.NotContain("Name only");
    }

    [Fact]
    public async Task Row06_the_AO_boundary_grid_and_base_layer_read_back()
    {
        await SendAndWaitAsync();
        JsonElement ao = Get($"/events/{TheGame()}/ao-config");

        ao.GetProperty("boundary").GetRawText().Should().Contain("-97.753");
        JsonElement grid = ao.GetProperty("grid");
        (grid.GetProperty("mode").GetString(), grid.GetProperty("cellMeters").GetInt32()).Should().Be(("Military", 100));

        // The default base layer is Satellite, which Tracking already has: nothing is sent, Tracking holds none.
        ao.GetProperty("basemap").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Row06_an_event_map_base_layer_reads_back_as_an_https_XYZ_template()
    {
        (await _owner.Client.PutAsJsonAsync($"api/plans/{_planId}/map/basemap", new { tileUrl = "https://tiles.example.invalid/{z}/{x}/{y}.png", attested = true })).EnsureSuccessStatusCode();
        await SendAndWaitAsync();

        JsonElement basemap = Get($"/events/{TheGame()}/ao-config").GetProperty("basemap");
        basemap.ValueKind.Should().Be(JsonValueKind.Object, "a null base layer would pass the next line only by accident");
        basemap.GetProperty("tileUrl").GetString().Should().Be("https://tiles.example.invalid/{z}/{x}/{y}.png");
    }

    [Fact]
    public async Task Row07_each_member_reads_only_the_points_meant_for_them_and_no_leaders_only_item_exists()
    {
        await SendAndWaitAsync();
        Guid id = TheGame();

        // Dana is in Viper (1st Platoon): side, platoon and squad. Kai is in Cobra (1st Platoon): not the Viper point.
        PointsSeenBy(id, _side.Dana.Email).Should().BeEquivalentTo("Rally point", "Platoon cache", "Squad RP");
        PointsSeenBy(id, "kai@example.com").Should().BeEquivalentTo("Rally point", "Platoon cache");
        // Sam is in 2nd Platoon, Larry in no unit: only the side's point.
        PointsSeenBy(id, "sam@example.com").Should().BeEquivalentTo("Rally point");
        PointsSeenBy(id, "larry@example.com").Should().BeEquivalentTo("Rally point");

        // Leaders only never reaches Tracking, for ANY member, and the control says the item exists in Planning.
        foreach (Seen m in RosterRead(id))
            Get($"/events/{id}/pois?asMember={m.Wire}").GetRawText().Should().NotContain("Leaders cache");
        _game.PointNames(id).Should().NotContain("Leaders cache").And.NotContain("Empty platoon point");
        _game.ZoneLabels(id).Should().BeEquivalentTo("Raven spawn");
        Get($"/events/{id}/zones").GetRawText().Should().NotContain("Leaders zone").And.NotContain("1st Platoon zone", "a zone has no audience in Tracking, so a platoon's zone stays home");
        (await _f.DbAsync(db => db.MapPois.CountAsync(p => p.FactionPlanId == _planId && p.LeadersOnly))).Should().BeGreaterThan(0, "control: the leaders-only point is in Planning");
    }

    [Fact]
    public async Task Row09_one_first_order_exists_and_a_second_run_adds_none()
    {
        await SendAndWaitAsync();
        _game.Counts(TheGame()).Orders.Should().Be(1);

        // Run the same job again with every part pending, as after a crash: the order has a client id, so Tracking makes it once.
        int posts = _f.TrackingApi.Requests.Count(r => r.Method == "POST" && r.PathAndQuery.EndsWith("/orders"));
        await _f.DbAsync(async db =>
        {
            SendJob j = await db.SendJobs.Include(x => x.Steps).SingleAsync(x => x.FactionPlanId == _planId);
            foreach (SendStep st in j.Steps) st.State = SendStepState.Pending;
            j.State = SendJobState.Queued;
            await db.SaveChangesAsync();
            return 0;
        });
        using (IServiceScope scope = _f.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<SendJobExecutor>().RunAsync(
                await _f.DbAsync(db => db.SendJobs.Where(j => j.FactionPlanId == _planId).Select(j => j.Id).SingleAsync()), default);

        _f.TrackingApi.Requests.Count(r => r.Method == "POST" && r.PathAndQuery.EndsWith("/orders")).Should().Be(posts + 1, "the run did post the order again");
        _game.Counts(TheGame()).Orders.Should().Be(1, "and Tracking kept one");
    }

    [Fact]
    public async Task Row10_each_sent_player_is_mailed_once_and_Tracking_holds_no_extra_member()
    {
        await SendAndWaitAsync();
        var mails = _f.Email.Sent.Where(m => m.Subject.Contains("is in BLUFOR Tracking")).ToList();
        mails.Should().HaveCount(1, "only Dana is confirmed; the three imported players get no mail (M1c review M7)");
        mails.Select(m => m.To.ToLowerInvariant()).Should().OnlyHaveUniqueItems();

        // Planning mails; Tracking only marks rows. Every mailed person is a member Tracking holds, and the sender is mailed no one.
        HashSet<string> members = RosterRead(TheGame()).Select(m => m.Email).ToHashSet();
        mails.Select(m => m.To.ToLowerInvariant()).Should().OnlyContain(e => members.Contains(e));
        mails.Select(m => m.To).Should().NotContain(e => e.Equals(_owner.Email, StringComparison.OrdinalIgnoreCase));
        RosterRead(TheGame()).Should().HaveCount(6, "mailing adds nobody to the game");
    }

    [Fact]
    public async Task Row11_one_invite_code_has_roster_plus_ten_percent_and_expires_a_day_after_start()
    {
        await SendAndWaitAsync();
        JsonElement codes = Get($"/events/{TheGame()}/join-codes");
        JsonElement code = codes.EnumerateArray().Should().ContainSingle().Subject;
        code.GetProperty("kind").GetString().Should().Be("invite");
        code.GetProperty("maxUses").GetInt32().Should().Be(7, "6 places plus 10 percent, rounded up, never above 300");
        code.GetProperty("expiresAt").GetDateTimeOffset().Should().Be(new DateTimeOffset(2026, 12, 13, 15, 0, 0, TimeSpan.Zero));
        code.GetProperty("unitId").ValueKind.Should().Be(JsonValueKind.Null, "a walk-up has no unit");
    }

    [Fact]
    public async Task Row17_game_day_counts_are_the_check_ins_Tracking_holds_and_none_show_before_game_day()
    {
        // The per-player page; the default (one per squad) shows squads and no per-player counts (#1207).
        (await _owner.Client.PutAsJsonAsync($"api/plans/{_planId}/send/tracking-runners", new { setting = "everyPlayer" })).StatusCode.Should().Be(HttpStatusCode.OK);
        await SendAndWaitAsync();
        Guid id = TheGame();
        string[] players = [.. RosterRead(id).Select(m => m.Email).Where(e => e != _owner.Email.ToLowerInvariant())];
        _game.MarkPlayers(id, signedUp: true, checkedIn: true, players[0], players[1]);
        _game.MarkPlayers(id, signedUp: true, checkedIn: false, players[2]);

        // Before game day Tracking already reports two check-ins, and Planning shows none (review 2, M6).
        JsonElement before = await (await _owner.Client.GetAsync($"api/plans/{_planId}/send/game-day")).JsonAsync();
        before.GetProperty("checkedIn").ValueKind.Should().Be(JsonValueKind.Null);

        _f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero));
        JsonElement day = await (await _owner.Client.GetAsync($"api/plans/{_planId}/send/game-day")).JsonAsync();
        JsonElement[] live = [.. Get($"/events/{id}/roster").EnumerateArray()
            .Where(m => m.GetProperty("kind").GetString() == "Player" && !m.GetProperty("revoked").GetBoolean())];
        int tracked = live.Count(m => m.GetProperty("checkedIn").GetBoolean());
        tracked.Should().Be(2, "an empty roster read would make the next lines pass on zero");
        day.GetProperty("checkedIn").GetInt32().Should().Be(tracked);
        day.GetProperty("total").GetInt32().Should().Be(live.Length);
        day.GetProperty("notCheckedIn").GetInt32().Should().Be(live.Length - tracked);
    }

    [Fact]
    public async Task Row18_the_game_holds_the_link_back_to_the_plan_when_Tracking_lists_the_feature()
    {
        TrackingLists("events.planningLink");
        await SendAndWaitAsync();

        JsonElement g = Get($"/events/{TheGame()}");
        g.GetProperty("planningUrl").GetString().Should().Be($"{PlanningBase}/plans/{_planId}");
        g.GetProperty("planningEventId").GetString().Should().Be(_planId.ToString());
        g.GetProperty("planningSide").GetString().Should().Be("Raven");
        g.GetProperty("planningEventName").GetString().Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Row18_an_older_Tracking_holds_no_link_back()
    {
        // The control: no T3 in /meta, so no planning field is sent, and the game reads back none.
        TrackingLists();
        await SendAndWaitAsync();

        JsonElement g = Get($"/events/{TheGame()}");
        foreach (string f in new[] { "planningUrl", "planningEventId", "planningSide", "planningEventName" })
            g.GetProperty(f).ValueKind.Should().Be(JsonValueKind.Null, f);
    }

    [Fact]
    public async Task Row20_the_send_runs_with_the_senders_own_token_and_never_the_session()
    {
        await SendAndWaitAsync();
        string secret = _f.TrackingApi.Tokens!.All.Single().Secret;
        string session = _owner.Client.DefaultRequestHeaders.Authorization!.Parameter!;
        var calls = _f.TrackingApi.Requests.Where(r => r.PathAndQuery.StartsWith("/events") && r.PathAndQuery != "/events/mine").ToList();
        calls.Should().NotBeEmpty().And.OnlyContain(c => c.Authorization == $"Bearer {secret}");
        calls.Should().NotContain(c => c.Authorization == $"Bearer {session}");
    }

    [Fact]
    public async Task Row21_sending_into_an_owned_game_reads_back_as_the_same_game_and_a_foreign_game_is_refused()
    {
        // A game the sender does not own is refused before anything starts. (First: once a side is sent, a send is refused as alreadySent, #1268.)
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/send", new { into = Guid.NewGuid().ToString() });
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.ReasonAsync()).Should().Be("notYourGame");

        Guid mine = _game.AddOwnedGame("Raven ahead of time", new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero));
        await SendAndWaitAsync(new { into = mine.ToString() });

        _game.GameIds().Should().ContainSingle().Which.Should().Be(mine, "no second game was made");
        Get("/events/mine").EnumerateArray().Should().ContainSingle().Which.GetProperty("ownerIsMe").GetBoolean().Should().BeTrue();
        RosterRead(mine).Single(m => m.Email == _owner.Email.ToLowerInvariant()).Role.Should().Be("FactionLeader");
        RosterRead(mine).Should().HaveCountGreaterThan(1, "control: the side's roster did go into that game");
    }

    /// <summary>
    /// #1384. A send into a game the sender owns (Q23) kept the game's own start, and wrote no end and no zone. Row 1 says
    /// "start time from the event facts" for every send, so an owned game takes the plan's start, end and zone, the same
    /// as a new game. The plan's dates are a day and a time in the plan's zone: the second case ends on the day that
    /// Chicago moves its clocks (Sun Mar 14 2027), so the start is UTC-6 and the end is UTC-5.
    /// </summary>
    [Theory]
    [InlineData("2027-03-06", "09:00", "2027-03-06", "17:00", "2027-03-06T15:00:00Z", "2027-03-06T23:00:00Z")]
    [InlineData("2027-03-13", "09:00", "2027-03-14", "17:00", "2027-03-13T15:00:00Z", "2027-03-14T22:00:00Z")]
    public async Task Row21_an_owned_game_takes_the_plans_start_end_and_zone(string startsOn, string startsAt, string endsOn, string endsAt, string startUtc, string endUtc)
    {
        await PlanTimesAsync(startsOn, startsAt, endsOn, endsAt);
        TrackingLists(TrackingFeatures.EndsAtTimeZone);
        var gameStart = new DateTimeOffset(2027, 4, 10, 12, 0, 0, TimeSpan.Zero);
        Guid mine = _game.AddOwnedGame("Raven ahead of time", gameStart);
        Get($"/events/{mine}").GetProperty("startsAt").GetDateTimeOffset().Should().Be(gameStart, "control: the game has its own start before the send");
        Get($"/events/{mine}").GetProperty("endsAt").ValueKind.Should().Be(JsonValueKind.Null, "control: and no end");

        await SendAndWaitAsync(new { into = mine.ToString() });

        _game.GameIds().Should().ContainSingle().Which.Should().Be(mine, "no second game was made");
        JsonElement g = Get($"/events/{mine}");
        g.GetProperty("startsAt").GetDateTimeOffset().Should().Be(DateTimeOffset.Parse(startUtc));
        g.GetProperty("endsAt").GetDateTimeOffset().Should().Be(DateTimeOffset.Parse(endUtc));
        g.GetProperty("timeZone").GetString().Should().Be("America/Chicago");
    }

    [Fact]
    public async Task Row21_an_owned_game_on_an_older_Tracking_takes_the_start_and_no_end()
    {
        // The control for the test above: a Tracking whose /meta lacks T2 gets the start only, as a new game does.
        await PlanTimesAsync("2027-03-06", "09:00", "2027-03-06", "17:00");
        TrackingLists();
        Guid mine = _game.AddOwnedGame("Raven ahead of time", new DateTimeOffset(2027, 4, 10, 12, 0, 0, TimeSpan.Zero));

        await SendAndWaitAsync(new { into = mine.ToString() });

        JsonElement g = Get($"/events/{mine}");
        g.GetProperty("startsAt").GetDateTimeOffset().Should().Be(new DateTimeOffset(2027, 3, 6, 15, 0, 0, TimeSpan.Zero));
        g.GetProperty("endsAt").ValueKind.Should().Be(JsonValueKind.Null);
        g.GetProperty("timeZone").ValueKind.Should().Be(JsonValueKind.Null);
    }

    private Task PlanTimesAsync(string startsOn, string startsAt, string endsOn, string endsAt) => _f.DbAsync(async db =>
    {
        FactionPlan p = await db.FactionPlans.SingleAsync(x => x.Id == _planId);
        (p.StartsOn, p.StartsAtTime, p.EndsOn, p.EndsAtTime) = (DateOnly.Parse(startsOn), TimeOnly.Parse(startsAt), DateOnly.Parse(endsOn), TimeOnly.Parse(endsAt));
        p.TimeZone = "America/Chicago";
        return await db.SaveChangesAsync();
    });

    [Fact]
    public async Task Row08_a_briefing_version_holds_what_a_player_may_read_and_never_a_co_leaders_section()
    {
        // Tracking has no GET route for the briefing yet, so the read is the version Tracking stored (the fake keeps
        // the body of every PUT). With no section marked, the first send has no briefing to carry; a "Send update" carries it later (#1066).
        // Tracking's features are set BEFORE the first send: since #1215 that send reads /meta (for the Planning
        // link) and TrackingMeta caches the answer for 5 minutes, so a feature added after it is never seen.
        _f.TrackingApi.On("GET meta", 200, """{"apiVersion":"1.0.4","features":["me","joinCodes.kind","events.briefing"]}""");
        await SendAndWaitAsync();
        _game.Briefings.Should().BeEmpty("no section is marked for Tracking yet, so the first send has no briefing to put");
        (await BriefingStepAsync()).GetProperty("detail").GetString().Should().Contain("No section is marked", "the part says the real reason (#1249)");

        await _f.DbAsync(async db =>
        {
            db.InfoSections.AddRange(
                new InfoSection { Id = Guid.NewGuid(), FactionPlanId = _planId, Title = "Co-leaders plan", PublishedTitle = "Co-leaders plan", PublishedBodyMarkdown = "COLEADER-SECRET", PublishedAt = DateTimeOffset.UtcNow, Audience = BriefingAudience.CoLeaders, PublishedAudience = BriefingAudience.CoLeaders, InTracking = true, Order = 8 },
                new InfoSection { Id = Guid.NewGuid(), FactionPlanId = _planId, Title = "Schedule", PublishedTitle = "Schedule", PublishedBodyMarkdown = "Gate 06:30", PublishedAt = DateTimeOffset.UtcNow, InTracking = true, Order = 9 });
            await db.SaveChangesAsync();
            return 0;
        });
        _f.Clock.Advance(TimeSpan.FromMinutes(1));
        JsonElement changes = (await (await _owner.Client.GetAsync($"api/plans/{_planId}/send/changes")).JsonAsync()).GetProperty("changes");
        string key = changes.EnumerateArray().Single(c => c.GetProperty("kind").GetString() == "briefing").GetProperty("key").GetString()!;
        (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/send/update", new { keys = new[] { key }, choices = new { } })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (_game.Briefings.Count == 0 && DateTime.UtcNow < until) await Task.Delay(100);

        string stored = _game.Briefings.Should().ContainSingle().Which;
        stored.Should().Contain("Gate 06:30", "a section for everyone is in the version");
        stored.Should().NotContain("COLEADER-SECRET", "a co-leaders section never leaves Planning");
        (await _f.DbAsync(db => db.InfoSections.CountAsync(s => s.FactionPlanId == _planId && s.PublishedAudience == BriefingAudience.CoLeaders))).Should().Be(1, "control: the co-leaders section exists in Planning");
    }

    private async Task<JsonElement> BriefingStepAsync()
    {
        JsonElement job = await (await _owner.Client.GetAsync($"api/plans/{_planId}/send")).JsonAsync();
        return job.GetProperty("steps").EnumerateArray().Single(x => x.GetProperty("key").GetString() == "briefing").Clone();
    }

    /// <summary>A published section marked for Tracking, with optional files saved in Planning's own store.</summary>
    private async Task SectionAsync(string title, string body, BriefingAudience audience, bool published, params string[] fileNames)
    {
        LocalFileService store = _f.Services.GetRequiredService<LocalFileService>();
        var section = new InfoSection
        {
            Id = Guid.NewGuid(), FactionPlanId = _planId, Title = title, BodyMarkdown = body, Audience = audience, InTracking = true, Order = 1,
            PublishedTitle = published ? title : null, PublishedBodyMarkdown = published ? body : null, PublishedAudience = audience, PublishedAt = published ? DateTimeOffset.UtcNow : null,
        };
        foreach (string name in fileNames)
        {
            string key = LocalFileService.Key(_planId, section.Id, Guid.NewGuid(), name);
            await store.SaveAsync(key, new MemoryStream([1, 2, 3, 4]), default);
            section.Attachments.Add(new InfoSectionAttachment { Id = Guid.NewGuid(), R2Key = key, FriendlyName = name, ContentType = "application/pdf", FileSizeBytes = 4 });
        }
        await _f.DbAsync(async db => { db.InfoSections.Add(section); await db.SaveChangesAsync(); return 0; });
    }

    [Fact]
    public async Task The_first_send_carries_the_marked_briefing_and_its_files_and_names_the_version()
    {
        _f.TrackingApi.On("GET meta", 200, """{"apiVersion":"1.0.4","features":["me","joinCodes.kind","events.briefing"]}""");
        await SectionAsync("Schedule", "Gate 06:30", BriefingAudience.Everyone, published: true, "map.pdf");
        await SendAndWaitAsync();

        string stored = _game.Briefings.Should().ContainSingle("the first send puts the briefing (#1249)").Which;
        stored.Should().Contain("Gate 06:30");
        _game.BriefingFiles.Should().Equal("map.pdf");
        stored.Should().Contain("00000001", "the PUT names the uploaded file");
        (await BriefingStepAsync()).GetProperty("detail").GetString().Should().Contain("version 1").And.Contain("1 file");
    }

    [Fact]
    public async Task The_first_send_keeps_a_file_on_a_leaders_only_section_in_Planning()
    {
        _f.TrackingApi.On("GET meta", 200, """{"apiVersion":"1.0.4","features":["me","joinCodes.kind","events.briefing"]}""");
        await SectionAsync("Leaders plan", "LEADERS-TEXT", BriefingAudience.Leaders, published: true, "leaders-only.pdf");
        await SendAndWaitAsync();

        _game.Briefings.Should().ContainSingle().Which.Should().Contain("LEADERS-TEXT").And.Contain("leaders");
        _game.BriefingFiles.Should().BeEmpty("Tracking has one file list for the whole version, so a leaders-only file would reach every player");
        (await BriefingStepAsync()).GetProperty("detail").GetString().Should().Contain("stay in Planning");
    }

    [Fact]
    public async Task The_first_send_says_when_a_marked_section_is_not_published_and_sends_no_briefing()
    {
        _f.TrackingApi.On("GET meta", 200, """{"apiVersion":"1.0.4","features":["me","joinCodes.kind","events.briefing"]}""");
        await SectionAsync("Draft", "not yet", BriefingAudience.Everyone, published: false);
        await SendAndWaitAsync();

        _game.Briefings.Should().BeEmpty();
        JsonElement step = await BriefingStepAsync();
        step.GetProperty("state").GetString().Should().Be("skipped");
        step.GetProperty("detail").GetString().Should().Contain("not published");
    }

    [Fact]
    public async Task The_first_send_does_not_stop_when_Tracking_has_no_briefing_route()
    {
        _f.TrackingApi.On("GET meta", 200, """{"apiVersion":"1.0.4","features":["me","joinCodes.kind"]}""");
        await SectionAsync("Schedule", "Gate 06:30", BriefingAudience.Everyone, published: true);
        await SendAndWaitAsync();   // fails the test if the job stops

        _game.Briefings.Should().BeEmpty();
        (await BriefingStepAsync()).GetProperty("detail").GetString().Should().Contain("does not have the Event briefing");
    }

    [Fact]
    public async Task Row19_withdraw_ends_the_game_and_Tracking_reads_it_back_as_Ended()
    {
        await SendAndWaitAsync();
        Guid id = TheGame();
        Get($"/events/{id}").GetProperty("state").GetString().Should().NotBe("Ended", "control: the game is live before");

        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/withdraw", new { confirmName = "Raven" });
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());

        Get($"/events/{id}").GetProperty("state").GetString().Should().Be("Ended");
        // The members stay: withdrawing ends the game, it does not delete the roster.
        RosterRead(id).Should().HaveCount(6);
    }

    [Fact]
    public async Task Row12_a_move_made_in_Planning_reads_back_as_the_players_new_unit()
    {
        await SendAndWaitAsync();
        Guid id = TheGame();
        RosterRead(id).Single(m => m.Email == "kai@example.com").Unit.Should().Be("1st Platoon/1-2 Cobra", "control: where the send put Kai");
        await PlayerAsync("kai@example.com", p => { p.SquadId = null; p.PlatoonId = _side.SecondPlatoon; });
        await UpdateAsync("move:kai@example.com");
        RosterRead(id).Single(m => m.Email == "kai@example.com").Unit.Should().Be("2nd Platoon");
        RosterRead(id).Should().HaveCount(6, "a move adds nobody");
    }

    [Fact]
    public async Task Row13_a_role_change_reads_back_and_keeps_the_unit_a_marshal_set_in_the_field()
    {
        await SendAndWaitAsync();
        Guid id = TheGame();
        string dana = _side.Dana.Email.ToLowerInvariant();
        _game.MoveMember(id, dana, "2nd Platoon");   // a marshal moves her in Tracking
        await PlayerAsync(dana, p => p.UnitRole = UnitRole.PlatoonLeader);
        await UpdateAsync($"role:{dana}");
        Seen now = RosterRead(id).Single(m => m.Email == dana);
        (now.Role, now.Unit, now.Callsign).Should().Be(("PlatoonLeader", "2nd Platoon", "VIPER"), "the row carried Tracking's unit and callsign");
    }

    [Fact]
    public async Task Row14_a_removal_reads_back_as_revoked_and_the_row_stays()
    {
        await SendAndWaitAsync();
        Guid id = TheGame();
        RosterRead(id).Single(m => m.Email == "sam@example.com").Revoked.Should().BeFalse("control: Sam is in the game");
        await PlayerAsync("sam@example.com", p => p.Status = RosterStatus.Lapsed);
        await UpdateAsync("remove:sam@example.com");
        RosterRead(id).Single(m => m.Email == "sam@example.com").Revoked.Should().BeTrue();
        RosterRead(id).Count(m => m.Revoked).Should().Be(1, "nobody else was revoked");
    }

    [Fact]
    public async Task Row15_a_moved_start_reads_back_on_the_game_and_on_the_walk_up_code()
    {
        await SendAndWaitAsync();
        Guid id = TheGame();
        Get($"/events/{id}").GetProperty("startsAt").GetDateTimeOffset().Should().Be(new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero), "control: the first start");
        await _f.DbAsync(async db => { (await db.FactionPlans.SingleAsync(p => p.Id == _planId)).StartsOn = new DateOnly(2026, 12, 19); await db.SaveChangesAsync(); return 0; });
        await UpdateAsync("start");
        Get($"/events/{id}").GetProperty("startsAt").GetDateTimeOffset().Should().Be(new DateTimeOffset(2026, 12, 19, 15, 0, 0, TimeSpan.Zero));
        Get($"/events/{id}/join-codes").EnumerateArray().Single().GetProperty("expiresAt").GetDateTimeOffset()
            .Should().Be(new DateTimeOffset(2026, 12, 20, 15, 0, 0, TimeSpan.Zero), "the code moves with the game");
    }

    [Fact]
    public async Task Row16_a_rename_reads_back_as_the_same_unit_with_the_new_name()
    {
        // Features before the first send, for the same /meta cache reason as Row08.
        _f.TrackingApi.On("GET meta", 200, TrackingFixtures.MetaWithRename);
        await SendAndWaitAsync();
        Guid id = TheGame();
        var before = Get($"/events/{id}/units").EnumerateArray().Single(u => u.GetProperty("name").GetString() == "1-1 Viper");
        int wire = before.GetProperty("wireId").GetInt32();
        await _f.DbAsync(async db => { (await db.Squads.SingleAsync(s => s.Id == _side.ViperSquad)).Name = "1-1 Viper II"; await db.SaveChangesAsync(); return 0; });
        await UpdateAsync($"unit:{_side.ViperSquad}");
        var units = Get($"/events/{id}/units").EnumerateArray().ToList();
        units.Should().HaveCount(5, "a rename is not a new unit");
        units.Single(u => u.GetProperty("wireId").GetInt32() == wire).GetProperty("name").GetString().Should().Be("1-1 Viper II");
    }
}
