using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Send;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;
using MilsimPlanning.Api.Tests.Plans;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// The send check and preview, board G01 (#1050): every check, through the API.
///
/// <para>EVERY CHECK IS TESTED BOTH WAYS. <see cref="ReadyAsync"/> builds a side that passes all eight
/// required rows, and the first test proves it does. Each later test then breaks ONE thing on such a side
/// and asserts that exactly that row fails and the other seven stay ok. So "this row fails" cannot be a
/// side that was never ready, and "the others stay ok" cannot be a check that fails everything.</para>
/// </summary>
public class SendCheckTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;

    private static readonly string[] RequiredKeys = ["ao", "facts", "coLeaders", "tileTest", "pack", "callsigns", "names", "walkUp", "storeLinks"];

    private const string Square = """{"type":"Polygon","coordinates":[[[-97.753,30.247],[-97.744,30.2462],[-97.7448,30.253],[-97.753,30.247]]]}""";

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync();
    }

    public async Task DisposeAsync() => await SendFixture.DisposeSettledAsync(_f);

    private string Route(string path) => $"api/plans/{_planId}/{path}";

    /// <summary>A side that passes every required row: facts, an AO with a passed tile test, a confirmed co-leader.</summary>
    private async Task ReadyAsync()
    {
        await _f.DbAsync(async db =>
        {
            FactionPlan p = await db.FactionPlans.SingleAsync(x => x.Id == _planId);
            p.StartsOn = new DateOnly(2026, 12, 12); p.StartsAtTime = new TimeOnly(9, 0);
            p.EndsOn = new DateOnly(2026, 12, 13); p.EndsAtTime = new TimeOnly(13, 0);
            p.TimeZone = "America/Chicago"; p.ShortName = "Raven";
            await db.SaveChangesAsync();
            return 0;
        });
        (await _owner.Client.PutAsync(Route("map/boundary"), JsonContent.Create(JsonDocument.Parse(Square).RootElement))).EnsureSuccessStatusCode();
        (await _owner.Client.PostAsync(Route("map/tile-test"), null)).EnsureSuccessStatusCode();

        Person atlas = await _f.NewCoLeaderAsync(_planId);
        await _f.ConfirmEmailAsync(atlas.Client, atlas.Email);
        await _f.DbAsync(async db => { (await db.Accounts.SingleAsync(a => a.Id == atlas.Id)).DisplayName = "Atlas Smith"; await db.SaveChangesAsync(); return 0; });
    }

    private async Task<JsonElement> CheckAsync(Person? who = null)
    {
        HttpResponseMessage res = await (who ?? _owner).Client.GetAsync(Route("send/check"));
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        return await res.JsonAsync();
    }

    private static JsonElement RowOf(JsonElement check, string key) =>
        check.GetProperty("required").EnumerateArray().Concat(check.GetProperty("recommended").EnumerateArray())
            .Single(r => r.GetProperty("key").GetString() == key);

    private static string State(JsonElement check, string key) => RowOf(check, key).GetProperty("state").GetString()!;

    /// <summary>Asserts that exactly <paramref name="failing"/> fails, every other required row is ok, and the send is blocked.</summary>
    private static void OnlyThisFails(JsonElement check, params string[] failing)
    {
        foreach (string key in RequiredKeys)
            State(check, key).Should().Be(failing.Contains(key) ? "fail" : "ok", $"row {key}");
        check.GetProperty("canSend").GetBoolean().Should().BeFalse();
        check.GetProperty("readiness").GetProperty("requiredReady").GetInt32().Should().Be(RequiredKeys.Length - failing.Length);
    }

    private Task<Guid> AddAsync(string name, string? email, string? callsign, RosterStatus status = RosterStatus.OnTheSide,
        Guid? squadId = null, Guid? platoonId = null, UnitRole unit = UnitRole.Player, Guid? accountId = null) =>
        _f.DbAsync(async db =>
        {
            var row = new EventPlayer { FactionPlanId = _planId, Name = name, Email = email?.ToLowerInvariant(), Callsign = callsign, Status = status,
                SquadId = squadId, PlatoonId = platoonId, UnitRole = unit, AccountId = accountId };
            db.EventPlayers.Add(row);
            await db.SaveChangesAsync();
            return row.Id;
        });

    // ── The control, and the shape ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_ready_side_passes_all_nine_required_rows_and_may_send()
    {
        await ReadyAsync();
        JsonElement check = await CheckAsync();

        check.GetProperty("required").EnumerateArray().Select(r => r.GetProperty("key").GetString()).Should().Equal(RequiredKeys);
        foreach (string key in RequiredKeys) State(check, key).Should().Be("ok", $"row {key}: {RowOf(check, key)}");
        check.GetProperty("canSend").GetBoolean().Should().BeTrue();
        check.GetProperty("recommended").GetArrayLength().Should().Be(0);
        JsonElement readiness = check.GetProperty("readiness");
        (readiness.GetProperty("requiredTotal").GetInt32(), readiness.GetProperty("requiredReady").GetInt32(), readiness.GetProperty("toLookAt").GetInt32(), readiness.GetProperty("text").GetString())
            .Should().Be((9, 9, 0, "Ready"));

        // The board's own words.
        RowOf(check, "facts").GetProperty("detail").GetString().Should().Be("Sat Dec 12, 09:00 – Sun Dec 13, 13:00, Central");
        RowOf(check, "coLeaders").GetProperty("detail").GetString().Should().Be("Atlas confirmed. Roles go only to confirmed emails.");
        RowOf(check, "ao").GetProperty("detail").GetString().Should().StartWith("Drawn · ");
        RowOf(check, "callsigns").GetProperty("detail").GetString().Should().Be("0 checked, all unique");
        check.GetProperty("heading").GetProperty("opforName").GetString().Should().Be("OPFOR");
    }

    // ── Each required row fails for its own reason ───────────────────────────────────────────────

    [Fact]
    public async Task No_AO_fails_the_AO_row_and_the_map_rows_that_need_it()
    {
        await ReadyAsync();
        (await _owner.Client.PutAsJsonAsync(Route("map/boundary"), new { })).EnsureSuccessStatusCode();
        JsonElement check = await CheckAsync();
        foreach (string key in new[] { "ao", "tileTest", "pack" }) State(check, key).Should().Be("fail", key);
        foreach (string key in new[] { "facts", "coLeaders", "callsigns", "names", "walkUp" }) State(check, key).Should().Be("ok", key);
        RowOf(check, "ao").GetProperty("actionPath").GetString().Should().Be("map/edit");
    }

    [Fact]
    public async Task A_missing_start_or_end_fails_the_game_start_and_end_row_and_names_what_is_missing()
    {
        await ReadyAsync();
        await _f.DbAsync(async db =>
        {
            FactionPlan p = await db.FactionPlans.SingleAsync(x => x.Id == _planId);
            p.EndsAtTime = null; p.TimeZone = null;
            await db.SaveChangesAsync();
            return 0;
        });
        JsonElement check = await CheckAsync();
        OnlyThisFails(check, "facts");
        RowOf(check, "facts").GetProperty("detail").GetString().Should().Contain("time zone").And.Contain("end time");
    }

    [Fact]
    public async Task A_co_leader_whose_email_is_not_confirmed_fails_that_row_by_name()
    {
        await ReadyAsync();
        Person bravo = await _f.NewCoLeaderAsync(_planId);   // never confirmed
        await _f.DbAsync(async db => { (await db.Accounts.SingleAsync(a => a.Id == bravo.Id)).DisplayName = "Bravo Jones"; await db.SaveChangesAsync(); return 0; });
        JsonElement check = await CheckAsync();
        OnlyThisFails(check, "coLeaders");
        RowOf(check, "coLeaders").GetProperty("detail").GetString().Should().Be("Bravo has not confirmed. Roles go only to confirmed emails.");
    }

    [Fact]
    public async Task A_failed_tile_test_fails_only_the_tile_row()
    {
        await ReadyAsync();
        _f.Tiles.Missing.Add(16);
        (await _owner.Client.PostAsync(Route("map/tile-test"), null)).EnsureSuccessStatusCode();
        JsonElement check = await CheckAsync();
        OnlyThisFails(check, "tileTest");
        RowOf(check, "tileTest").GetProperty("detail").GetString().Should().StartWith("Zoom 16 failed");
    }

    [Fact]
    public async Task A_huge_map_pack_is_a_warning_to_look_at_and_does_not_block_the_send()
    {
        await ReadyAsync();
        string big = """{"type":"Polygon","coordinates":[[[-99.5,29.0],[-95.5,29.0],[-95.5,32.0],[-99.5,29.0]]]}""";
        (await _owner.Client.PutAsync(Route("map/boundary"), JsonContent.Create(JsonDocument.Parse(big).RootElement))).EnsureSuccessStatusCode();
        (await _owner.Client.PostAsync(Route("map/tile-test"), null)).EnsureSuccessStatusCode();
        JsonElement check = await CheckAsync();

        State(check, "pack").Should().Be("warn");
        check.GetProperty("canSend").GetBoolean().Should().BeTrue("Tracking warns a large pack; it does not refuse one");
        JsonElement r = check.GetProperty("readiness");
        (r.GetProperty("requiredReady").GetInt32(), r.GetProperty("toLookAt").GetInt32(), r.GetProperty("text").GetString()).Should().Be((9, 1, "Ready · 1 to look at"));
    }

    // ── Callsigns ────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("viper", null, "VIPER is used by 2 players")]               // the same callsign without case
    [InlineData("", null, "Player B has no callsign")]
    [InlineData("ŻUBR", null, "cannot be stored in Tracking")]         // Z with a dot: outside Latin-1
    [InlineData("jane@gmail.com", null, "cannot be stored in Tracking")]     // an email is a mis-mapped column
    [InlineData("THIRTY-THREE-CHARACTERS-LONG-XXXX", null, "cannot be stored in Tracking")]
    public async Task A_duplicate_blank_or_unstorable_callsign_blocks_the_send(string second, string? third, string expected)
    {
        await ReadyAsync();
        await AddAsync("Player A", "a@example.com", "VIPER");
        await AddAsync("Player B", "b@example.com", second);
        if (third is not null) await AddAsync("Player C", "c@example.com", third);

        JsonElement check = await CheckAsync();
        OnlyThisFails(check, "callsigns");
        RowOf(check, "callsigns").GetProperty("items").EnumerateArray().Select(i => i.GetString()).Should().Contain(i => i!.Contains(expected));
        RowOf(check, "callsigns").GetProperty("actionPath").GetString().Should().Be("roster");
    }

    [Fact]
    public async Task Callsigns_that_are_fine_pass_and_only_players_who_are_sent_count()
    {
        await ReadyAsync();
        await AddAsync("Player A", "a@example.com", "VIPER");
        await AddAsync("Player B", "b@example.com", "Señor");                        // Latin-1: fine
        await AddAsync("Player C", "c@example.com", new string('x', 32));                // exactly 32: fine
        // None of these is sent, so none of them can break the check:
        await AddAsync("A place", null, "VIPER");                                         // no email: a place nobody claimed
        await AddAsync("Waitlisted", "w@example.com", "VIPER", RosterStatus.Waitlisted);   // not on the side yet
        await AddAsync("Lapsed", "l@example.com", null, RosterStatus.Lapsed);

        JsonElement check = await CheckAsync();
        State(check, "callsigns").Should().Be("ok");
        RowOf(check, "callsigns").GetProperty("detail").GetString().Should().Be("3 checked, all unique");
    }

    // ── Names ────────────────────────────────────────────────────────────────────────────────────

    private async Task AddUnitsAsync(string platoon, string squad) =>
        await _f.AddUnitsAsync(_planId, platoon, squad);

    [Fact]
    public async Task The_whole_unit_label_must_fit_32_characters_not_each_name()
    {
        await ReadyAsync();
        // 15 + 1 + 16 = 32: fits, to the character.
        await AddUnitsAsync("1st Platoon Fwd", "Alpha Squad Ones");
        State(await CheckAsync(), "names").Should().Be("ok");

        // 20 + 1 + 20 = 41: each name is under 32 and the label is not.
        await AddUnitsAsync("Twenty Characters 20", "Squad With Twenty 20");
        JsonElement check = await CheckAsync();
        OnlyThisFails(check, "names");
        RowOf(check, "names").GetProperty("detail").GetString().Should().Contain("1 unit label longer than 32 characters: Twenty Characters 20/Squad With Twenty 20");
    }

    [Fact]
    public async Task A_slash_inside_a_unit_name_blocks_the_send_because_Tracking_splits_at_it()
    {
        await ReadyAsync();
        await AddUnitsAsync("1st Platoon", "Alpha/Bravo");
        JsonElement check = await CheckAsync();
        OnlyThisFails(check, "names");
        RowOf(check, "names").GetProperty("detail").GetString().Should().Contain("Alpha/Bravo").And.Contain("splits a unit label at");
    }

    [Fact]
    public async Task Two_units_with_one_name_block_the_send_because_Tracking_would_merge_them()
    {
        await ReadyAsync();
        await AddUnitsAsync("1st Platoon", "Alpha");
        await AddUnitsAsync("1ST PLATOON", "Bravo");   // the same platoon name, another case
        JsonElement check = await CheckAsync();
        OnlyThisFails(check, "names");
        RowOf(check, "names").GetProperty("detail").GetString().Should().Contain("1st Platoon is named twice").And.Contain("Tracking would merge");
    }

    [Fact]
    public async Task A_zone_for_one_platoon_is_a_row_to_look_at_because_Tracking_zones_have_no_audience()
    {
        await ReadyAsync();
        (Guid platoon, _) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        (await _owner.Client.PostAsJsonAsync(Route("map/zones"), new { type = "Staging", polygon = JsonDocument.Parse(Square).RootElement, label = "Plt zone", audience = new { scope = "Platoon", unitId = platoon } })).EnsureSuccessStatusCode();
        (await _owner.Client.PostAsJsonAsync(Route("map/zones"), new { type = "Staging", polygon = JsonDocument.Parse(Square).RootElement, label = "Side zone", audience = new { scope = "Faction" } })).EnsureSuccessStatusCode();
        (await _owner.Client.PostAsJsonAsync(Route("map/zones"), new { type = "Staging", polygon = JsonDocument.Parse(Square).RootElement, label = "Leaders zone", audience = new { scope = "Leaders" } })).EnsureSuccessStatusCode();

        JsonElement check = await CheckAsync();
        JsonElement row = RowOf(check, "unitZones");
        row.GetProperty("title").GetString().Should().Be("1 zone for one platoon or squad is not sent", "the side's zone and the leaders-only zone are not this row");
        row.GetProperty("state").GetString().Should().Be("warn");
        check.GetProperty("canSend").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task The_names_row_is_the_one_validate_map_gives()
    {
        await ReadyAsync();
        await AddUnitsAsync("Twenty Characters 20", "Squad With Twenty 20");
        JsonElement check = await CheckAsync();
        JsonElement fromMap = await _owner.Client.GetFromJsonAsync<JsonElement>(Route("map/check"));
        JsonElement mapRow = fromMap.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("key").GetString() == "names");
        RowOf(check, "names").GetProperty("detail").GetString().Should().Be(mapRow.GetProperty("detail").GetString());
        foreach (string key in new[] { "ao", "tileTest", "pack" })
            RowOf(check, key).GetProperty("detail").GetString().Should().Be(fromMap.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("key").GetString() == key).GetProperty("detail").GetString());
    }

    // ── The walk-up code ─────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(164, 181)]    // the board's own example
    [InlineData(0, 1)]
    [InlineData(272, 300)]
    [InlineData(273, 300)]
    public void The_walk_up_code_is_the_roster_plus_ten_percent_and_never_over_300(int roster, int uses)
    {
        int wanted = (int)Math.Ceiling(roster * (1 + SendCheckService.WalkUpExtra));
        Math.Clamp(wanted, 1, SendCheckService.WalkUpMaxUses).Should().Be(uses);
    }

    [Fact]
    public async Task The_walk_up_row_says_the_uses_and_the_cap()
    {
        await ReadyAsync();
        for (int i = 0; i < 20; i++) await AddAsync($"P{i}", $"p{i}@example.com", $"CALL{i}");
        RowOf(await CheckAsync(), "walkUp").GetProperty("detail").GetString().Should().Be("Invite code: 22 uses (roster + 10%, max 300)");
    }

    // ── Recommended rows ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Unconfirmed_players_are_listed_as_sent_with_no_role()
    {
        await ReadyAsync();
        (Person confirmed, _) = await _f.NewPlayerAsync(_planId, "Confirmed Person", "ONE");
        await _f.ConfirmEmailAsync(confirmed.Client, confirmed.Email, _planId);
        await AddAsync("Dana Ruiz", "dana@example.com", "VIPER");
        await AddAsync("Sam Cole", "sam@example.com", "MAKO");

        JsonElement check = await CheckAsync();
        JsonElement row = RowOf(check, "unconfirmed");
        row.GetProperty("title").GetString().Should().Be("2 emails not confirmed");
        row.GetProperty("detail").GetString().Should().Be("Sent as players with no role, and we send them no email, until they confirm.");
        row.GetProperty("items").EnumerateArray().Select(i => i.GetString()).Should().BeEquivalentTo("VIPER", "MAKO");
        row.GetProperty("state").GetString().Should().Be("warn");
        check.GetProperty("canSend").GetBoolean().Should().BeTrue("an unconfirmed email is sent with no role; it does not block");
    }

    [Fact]
    public async Task Players_not_in_a_squad_and_places_not_claimed_are_counted_the_way_the_board_says()
    {
        await ReadyAsync();
        (Guid platoon, Guid squad) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        await AddAsync("In squad", "in@example.com", "IN", squadId: squad, platoonId: platoon);
        await AddAsync("Platoon lead", "pl@example.com", "PL", platoonId: platoon, unit: UnitRole.PlatoonLeader);   // a platoon leader sits at platoon level
        await AddAsync("Loose A", "la@example.com", "LA");
        await AddAsync("Loose B", "lb@example.com", "LB");
        await AddAsync("Name only 1", null, null);
        await AddAsync("Name only 2", null, null);

        JsonElement check = await CheckAsync();
        RowOf(check, "noSquad").GetProperty("title").GetString().Should().Be("2 players not in a squad");
        RowOf(check, "noSquad").GetProperty("items").EnumerateArray().Select(i => i.GetString()).Should().BeEquivalentTo("LA", "LB");
        RowOf(check, "places").GetProperty("title").GetString().Should().Be("2 places not claimed");
        RowOf(check, "places").GetProperty("detail").GetString().Should().Be("Names with no email are not sent.");
        RowOf(check, "places").GetProperty("actionPath").GetString().Should().Be("recruiting/places");
    }

    [Fact]
    public async Task A_radio_conflict_is_a_row_in_the_words_of_the_board()
    {
        await ReadyAsync();
        (await _owner.Client.PostAsJsonAsync(Route("radio/nets"), new { name = "Anvil", primaryChannel = "FRS3" })).EnsureSuccessStatusCode();
        (await _owner.Client.PostAsJsonAsync(Route("radio/nets"), new { name = "Spear", primaryChannel = "GMRS3" })).EnsureSuccessStatusCode();

        JsonElement check = await CheckAsync();
        JsonElement row = check.GetProperty("recommended").EnumerateArray().Single(r => r.GetProperty("key").GetString()!.StartsWith("radio:"));
        row.GetProperty("title").GetString().Should().Be("FRS 3 / GMRS 3 is used by two Raven nets");
        row.GetProperty("detail").GetString().Should().Be("Anvil and Spear.");
        (row.GetProperty("actionLabel").GetString(), row.GetProperty("actionPath").GetString()).Should().Be(("Fix", "radio"));
        check.GetProperty("canSend").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task A_side_with_nothing_to_look_at_has_no_recommended_rows()
    {
        await ReadyAsync();
        (Guid platoon, Guid squad) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        // One per squad is the default (#1207): a squad with no leader is something to look at, so Dana leads this one.
        (Person p, _) = await _f.NewPlayerAsync(_planId, "Dana", "VIPER");
        await _f.ConfirmEmailAsync(p.Client, p.Email, _planId);
        await _f.DbAsync(async db => { EventPlayer r = await db.EventPlayers.SingleAsync(x => x.FactionPlanId == _planId && x.AccountId == p.Id); r.SquadId = squad; r.UnitRole = UnitRole.SquadLeader; r.PlatoonId = platoon; await db.SaveChangesAsync(); return 0; });

        JsonElement check = await CheckAsync();
        check.GetProperty("recommended").GetArrayLength().Should().Be(0, check.GetProperty("recommended").ToString());
        check.GetProperty("readiness").GetProperty("text").GetString().Should().Be("Ready");
    }

    // ── The store links (#1274) ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Before this row, a server with no store links answered canSend true. The send then built the whole
    /// game in Tracking and stopped on the last part. The control is a side that is otherwise ready: with
    /// both good links (the other tests) every row is ok, so only this row can be the cause.
    /// </summary>
    [Theory]
    [InlineData("", "")]                                              // neither set
    [InlineData("https://apps.example.invalid/blufor", "")]           // one of two
    [InlineData("", "https://play.example.invalid/blufor")]
    [InlineData("http://apps.example.invalid/blufor", "https://play.example.invalid/blufor")]   // not https
    [InlineData("not a link", "https://play.example.invalid/blufor")]
    public async Task A_missing_or_unsafe_store_link_blocks_the_send_and_nothing_is_built(string apple, string play)
    {
        await SendFixture.DisposeSettledAsync(_f);
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Send:Enabled"] = "true", ["Send:AppStoreUrl"] = apple, ["Send:PlayStoreUrl"] = play });
        var game = new FakeTrackingGame();
        _f.TrackingApi.Game = game;
        (_owner, _planId) = await _f.NewPlanAsync();
        await ReadyAsync();

        JsonElement check = await CheckAsync();
        OnlyThisFails(check, "storeLinks");
        RowOf(check, "storeLinks").GetProperty("detail").GetString().Should().Contain("Tell support");

        HttpResponseMessage send = await _owner.Client.PostAsJsonAsync(Route("send"), new { });
        send.StatusCode.Should().Be(HttpStatusCode.Conflict, "the start is refused, so no game is made first");
        game.GameIds().Should().BeEmpty();
    }

    // ── One wording ──────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(1, 7, 0, "1 of 7 ready")]
    [InlineData(7, 7, 0, "Ready")]
    [InlineData(7, 7, 2, "Ready · 2 to look at")]
    [InlineData(6, 7, 2, "6 of 7 ready")]
    [InlineData(0, 8, 0, "0 of 8 ready")]
    public void Readiness_has_one_wording(int ready, int total, int toLookAt, string text) =>
        SendCheckService.ReadinessText(ready, total, toLookAt).Should().Be(text);

    [Fact]
    public async Task My_plans_the_check_and_the_assistant_say_the_same_thing()
    {
        await ReadyAsync();
        await AddAsync("Dana Ruiz", "dana@example.com", "VIPER");   // one to look at: not confirmed, and not in a squad

        JsonElement check = await CheckAsync();
        string text = check.GetProperty("readiness").GetProperty("text").GetString()!;
        text.Should().Be("Ready · 2 to look at");

        JsonElement mine = await _owner.Client.GetFromJsonAsync<JsonElement>("api/plans");
        JsonElement row = mine.GetProperty("lead").EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == _planId);
        row.GetProperty("readiness").GetProperty("text").GetString().Should().Be(text, "the My plans bar reads the check");
        row.GetProperty("readiness").GetRawText().Should().Be(check.GetProperty("readiness").GetRawText());

        HttpClient bot = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Claude", scope: "read"));
        (JsonElement tool, bool isError) = await McpCreatePlanTests.CallAsync(bot, "get_send_readiness", new { planId = _planId });
        isError.Should().BeFalse(tool.ToString());
        tool.GetProperty("readiness").GetProperty("text").GetString().Should().Be(text, "the MCP tool reads the same check");
        tool.GetProperty("canSend").GetBoolean().Should().Be(check.GetProperty("canSend").GetBoolean());
        tool.GetProperty("required").EnumerateArray().Select(r => r.GetProperty("key").GetString()).Should().Equal(RequiredKeys);
    }

    [Fact]
    public async Task Only_a_side_that_is_not_sent_yet_and_that_the_person_owns_shows_readiness_on_My_plans()
    {
        await ReadyAsync();
        Person coLeader = await _f.NewCoLeaderAsync(_planId);
        (Person player, _) = await _f.NewPlayerAsync(_planId);
        await _f.ConfirmEmailAsync(player.Client, player.Email, _planId);

        JsonElement own = (await _owner.Client.GetFromJsonAsync<JsonElement>("api/plans")).GetProperty("lead").EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == _planId);
        own.TryGetProperty("readiness", out JsonElement r).Should().BeTrue();
        r.ValueKind.Should().Be(JsonValueKind.Object, "the control: the owner of an unsent side sees it");

        JsonElement helping = (await coLeader.Client.GetFromJsonAsync<JsonElement>("api/plans")).GetProperty("helpPlan").EnumerateArray().Single();
        helping.GetProperty("readiness").ValueKind.Should().Be(JsonValueKind.Null);
        JsonElement playing = (await player.Client.GetFromJsonAsync<JsonElement>("api/plans")).GetProperty("playIn").EnumerateArray().Single();
        playing.GetProperty("readiness").ValueKind.Should().Be(JsonValueKind.Null);

        await _f.DbAsync(async db => { (await db.FactionPlans.SingleAsync(p => p.Id == _planId)).Status = PlanStatus.InTracking; await db.SaveChangesAsync(); return 0; });
        JsonElement sent = (await _owner.Client.GetFromJsonAsync<JsonElement>("api/plans")).GetProperty("lead").EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == _planId);
        sent.GetProperty("readiness").ValueKind.Should().Be(JsonValueKind.Null, "a side already in Tracking has nothing left to be ready for");
    }

    // ── What is not sent, and what Tracking gets ─────────────────────────────────────────────────

    [Fact]
    public async Task What_is_not_sent_is_G09s_list_in_its_order_with_what_Planning_can_count()
    {
        await ReadyAsync();
        // G09's note: "Never sent: emergency contacts, ticket numbers, join answers, change requests, announcements,
        // the trace layer, leaders-only points, co-leaders-only sections, unclaimed places."
        string[] g09 = ["Emergency contacts", "Ticket numbers", "Join answers", "Change requests", "Announcements", "The trace layer", "Leaders-only points", "Co-leaders-only sections", "Unclaimed places"];

        JsonElement none = await CheckAsync();
        none.GetProperty("notSent").EnumerateArray().Select(n => n.GetProperty("label").GetString()).Should().Equal(g09);
        none.GetProperty("notSent").EnumerateArray().Should().OnlyContain(n => n.GetProperty("detail").ValueKind == JsonValueKind.Null, "nothing to count yet");

        (await _owner.Client.PostAsJsonAsync(Route("map/pois"), new { icon = "Hazard", color = 1, latE7 = 302_500_000, lonE7 = -977_500_000, radiusM = 0, objective = false, name = "Cache 1", audience = new { scope = "Leaders" } })).EnsureSuccessStatusCode();
        await AddAsync("Name only", null, null);
        await _f.DbAsync(async db => { db.MapTraceLayers.Add(new MapTraceLayer { FactionPlanId = _planId, FileName = "kestrel-field-map.pdf", ContentType = "application/pdf", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow }); await db.SaveChangesAsync(); return 0; });

        JsonElement full = await CheckAsync();
        full.GetProperty("notSent").EnumerateArray().Select(n => n.GetProperty("label").GetString()).Should().Equal(g09);
        string? Detail(string key) => full.GetProperty("notSent").EnumerateArray().Single(n => n.GetProperty("key").GetString() == key).GetProperty("detail").GetString();
        Detail("traceLayer").Should().Be("kestrel-field-map.pdf");
        Detail("leadersOnlyPoints").Should().Be("1 point: Cache 1");
        Detail("unclaimedPlaces").Should().Be("1 place");
    }

    [Fact]
    public async Task The_preview_says_what_Trackings_game_gets_and_leaves_out_what_it_cannot_count()
    {
        await ReadyAsync();
        await AddAsync("Dana Ruiz", "dana@example.com", "VIPER");
        JsonElement check = await CheckAsync();
        JsonElement[] preview = check.GetProperty("preview").EnumerateArray().ToArray();

        preview.Select(p => p.GetProperty("key").GetString()).Should().Equal("game", "start", "coLeaders", "roster", "map", "briefing", "runners", "firstOrder", "emails");
        string Detail(string key) => preview.Single(p => p.GetProperty("key").GetString() == key).GetProperty("detail").GetString()!;
        preview[0].GetProperty("title").GetString().Should().Be("1 game: OP: KESTREL RIDGE · Raven");
        Detail("game").Should().Contain("Only Raven (Task Force Raven): OPFOR is not in it");
        Detail("start").Should().Be("Sat Dec 12, 09:00. The end time and the time zone stay in Planning.");
        Detail("roster").Should().Be("Raven's platoons and squads; 1 player with callsign and unit. Leader roles only for confirmed emails.");
        Detail("firstOrder").Should().Contain("Download the event map before you drive out.");
        Detail("firstOrder").Should().Contain("link to the help page");
        Detail("emails").Should().Contain("until Sun Dec 13, 09:00");
        // No section is marked, so the briefing row says nothing is sent. No "no BLUFOR account" row (Tracking owns accounts).
        Detail("briefing").Should().Be("Nothing: no section is marked \"In the Event briefing\".");
        check.GetRawText().Should().NotContainEquivalentOf("no BLUFOR account");
    }

    /// <summary>
    /// REVIEW-M1C m12: since #1249 the first send carries the Event briefing, so G01 must list it. The row counts
    /// the sections the send job reads: marked, published, never "co-leaders only". Each section below tests one
    /// part of that filter; drop one condition from the query and the count goes wrong.
    /// </summary>
    [Fact]
    public async Task The_preview_lists_the_Event_briefing_the_first_send_carries()
    {
        await ReadyAsync();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await _f.DbAsync(async db =>
        {
            Guid everyone = Guid.NewGuid();
            db.InfoSections.AddRange(
                new InfoSection { Id = everyone, FactionPlanId = _planId, Title = "Schedule", PublishedTitle = "Schedule", PublishedBodyMarkdown = "Gate 06:30", PublishedAt = now, InTracking = true, Order = 1 },
                new InfoSection { Id = Guid.NewGuid(), FactionPlanId = _planId, Title = "Leaders", PublishedTitle = "Leaders", PublishedBodyMarkdown = "x", PublishedAt = now, Audience = BriefingAudience.Leaders, PublishedAudience = BriefingAudience.Leaders, InTracking = true, Order = 2 },
                // Not sent: co-leaders only, not marked, and not published.
                new InfoSection { Id = Guid.NewGuid(), FactionPlanId = _planId, Title = "Co", PublishedTitle = "Co", PublishedBodyMarkdown = "x", PublishedAt = now, Audience = BriefingAudience.CoLeaders, PublishedAudience = BriefingAudience.CoLeaders, InTracking = true, Order = 3 },
                new InfoSection { Id = Guid.NewGuid(), FactionPlanId = _planId, Title = "Planning only", PublishedTitle = "Planning only", PublishedBodyMarkdown = "x", PublishedAt = now, InTracking = false, Order = 4 },
                new InfoSection { Id = Guid.NewGuid(), FactionPlanId = _planId, Title = "Draft", InTracking = true, Order = 5 });
            db.InfoSectionAttachments.Add(new InfoSectionAttachment { Id = Guid.NewGuid(), InfoSectionId = everyone, FriendlyName = "map.pdf", ContentType = "application/pdf", R2Key = "k", FileSizeBytes = 1 });
            await db.SaveChangesAsync();
            return 0;
        });

        JsonElement preview = (await CheckAsync()).GetProperty("preview");
        JsonElement row = preview.EnumerateArray().Single(p => p.GetProperty("key").GetString() == "briefing");
        row.GetProperty("title").GetString().Should().Be("Event briefing");
        row.GetProperty("detail").GetString().Should().Be(
            "2 sections: 1 for everyone, 1 for leaders only. 1 file from the sections for everyone. 1 marked section not published, so not sent.");
    }

    [Fact]
    public async Task The_opposing_side_is_called_by_the_plans_own_name()
    {
        await ReadyAsync();
        await _f.DbAsync(async db => { (await db.FactionPlans.SingleAsync(p => p.Id == _planId)).OpforName = "REDFOR"; await db.SaveChangesAsync(); return 0; });
        JsonElement check = await CheckAsync();
        check.GetProperty("heading").GetProperty("opforName").GetString().Should().Be("REDFOR");
        check.GetProperty("preview").EnumerateArray().First().GetProperty("detail").GetString().Should().Contain("REDFOR is not in it");
    }

    /// <summary>
    /// #1057: the tool is on the server with a description and a typed input schema, and a call is audit-logged
    /// "via AI assistant" on the plan it asked about. Each assertion below fails if the tool is renamed, loses
    /// its schema, or skips the audit filter.
    /// </summary>
    [Fact]
    public async Task The_tool_is_listed_with_a_schema_and_each_call_is_audited_via_the_AI_assistant()
    {
        HttpClient bot = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Claude", scope: "read"));

        (_, JsonElement list, _) = await McpTests.RpcAsync(bot, "tools/list");
        JsonElement tool = list.GetProperty("result").GetProperty("tools").EnumerateArray()
            .Single(t => t.GetProperty("name").GetString() == "get_send_readiness");
        tool.GetProperty("description").GetString().Should().Contain("ready to be sent");
        JsonElement schema = tool.GetProperty("inputSchema");
        schema.GetProperty("properties").TryGetProperty("planId", out _).Should().BeTrue("the plan id is the one input");
        schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()).Should().Contain("planId");

        (_, bool isError) = await McpCreatePlanTests.CallAsync(bot, "get_send_readiness", new { planId = _planId });
        isError.Should().BeFalse("a read token may read the check, and no confirm step applies");

        List<McpToolCall> rows = await _f.DbAsync(db => db.McpToolCalls.AsNoTracking()
            .Where(r => r.AccountId == _owner.Id && r.Tool == "get_send_readiness").ToListAsync());
        McpToolCall row = rows.Should().ContainSingle().Subject;
        row.Via.Should().Contain("AI assistant");
        row.Ok.Should().BeTrue();
        row.FactionPlanId.Should().Be(_planId, "the row shows in this plan's activity");
    }

    // ── Who may ask ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_player_and_a_stranger_are_refused_and_the_owner_and_a_co_leader_are_not()
    {
        (Person player, _) = await _f.NewPlayerAsync(_planId);
        Person stranger = await _f.PersonAsync();
        Person coLeader = await _f.NewCoLeaderAsync(_planId);

        (await player.Client.GetAsync(Route("send/check"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await stranger.Client.GetAsync(Route("send/check"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _owner.Client.GetAsync(Route("send/check"))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await coLeader.Client.GetAsync(Route("send/check"))).StatusCode.Should().Be(HttpStatusCode.OK);

        HttpClient botOfPlayer = _f.ClientWith(_f.Tracking.ApiToken(player.Id, player.Email, name: "Claude", scope: "write"));
        (JsonElement refused, bool isError) = await McpCreatePlanTests.CallAsync(botOfPlayer, "get_send_readiness", new { planId = _planId });
        isError.Should().BeTrue();
        refused.GetProperty("status").GetInt32().Should().Be(403);
    }

    // ── Send into a game you own ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_games_the_sender_owns_come_from_their_own_Tracking_session_and_only_unfinished_ones()
    {
        string mine = """
            [{"id":"7b1f6a52-4a9e-4d1d-9a3e-0c6f1f0a1001","wireId":3,"name":"Raven test game","location":null,"startsAt":"2026-11-30T15:00:00+00:00","state":"Scheduled","session":{"index":0,"count":1,"clockRunning":false},"myWireId":1,"role":"FactionLeader","revoked":false,"revokedAt":null,"myCallsign":"BARON","memberCount":12,"onMapCount":0,"phoneSetUp":false,"center":null,"hasBoundary":false,"leaderCallsign":"BARON","ownerIsMe":true},
             {"id":"2c1f6a52-4a9e-4d1d-9a3e-0c6f1f0a2002","wireId":2,"name":"Old game","location":null,"startsAt":"2026-10-01T15:00:00+00:00","state":"Ended","session":{"index":0,"count":1,"clockRunning":false},"myWireId":1,"role":"FactionLeader","revoked":false,"revokedAt":null,"myCallsign":"BARON","memberCount":40,"onMapCount":0,"phoneSetUp":true,"center":null,"hasBoundary":false,"leaderCallsign":"BARON","ownerIsMe":true},
             {"id":"3c1f6a52-4a9e-4d1d-9a3e-0c6f1f0a3003","wireId":4,"name":"Somebody else's game","location":null,"startsAt":"2026-12-20T15:00:00+00:00","state":"Scheduled","session":{"index":0,"count":1,"clockRunning":false},"myWireId":5,"role":"Soldier","revoked":false,"revokedAt":null,"myCallsign":"VIPER","memberCount":80,"onMapCount":0,"phoneSetUp":true,"center":null,"hasBoundary":false,"leaderCallsign":"ATLAS","ownerIsMe":false}]
            """;
        _f.TrackingApi.On("GET events/mine", 200, mine);

        JsonElement res = await _owner.Client.GetFromJsonAsync<JsonElement>(Route("send/games"));
        JsonElement game = res.GetProperty("games").EnumerateArray().Should().ContainSingle().Subject;
        (game.GetProperty("name").GetString(), game.GetProperty("memberCount").GetInt32()).Should().Be(("Raven test game", 12));

        string bearer = _owner.Client.DefaultRequestHeaders.Authorization!.Parameter!;
        _f.TrackingApi.Requests.Single(r => r.PathAndQuery == "/events/mine").Authorization.Should().Be($"Bearer {bearer}");
    }

    [Fact]
    public async Task The_games_list_is_session_only_staff_only_and_says_when_Tracking_is_down()
    {
        HttpClient bot = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Claude", scope: "write"));
        HttpResponseMessage viaToken = await bot.GetAsync(Route("send/games"));
        viaToken.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viaToken.ReasonAsync()).Should().Be("interactiveOnly");

        (Person player, _) = await _f.NewPlayerAsync(_planId);
        (await player.Client.GetAsync(Route("send/games"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _f.TrackingApi.Requests.Where(r => r.PathAndQuery.StartsWith("/events/mine")).Should().BeEmpty("nothing was asked of Tracking for a refused caller");

        // No fixture for the route: Tracking cannot be reached.
        (await _owner.Client.GetAsync(Route("send/games"))).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }
}
