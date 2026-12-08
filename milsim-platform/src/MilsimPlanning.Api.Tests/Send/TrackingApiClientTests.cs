using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Send;
using MilsimPlanning.Api.Tests.Fixtures;
using static MilsimPlanning.Api.Tests.Send.TrackingFixtures;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// The Tracking API client (#1048), call by call. Every method of <see cref="ITrackingApi"/> has a
/// case in <see cref="CaseList"/>: the REAL client runs over <see cref="FakeTrackingApiServer"/>, and each
/// case checks the verb and path, the bearer, the exact set of JSON fields sent, and that the answer
/// parses into the typed result. A completeness test fails when a method is added with no case, so a
/// new call cannot ship uncovered.
/// </summary>
public class TrackingApiClientTests
{
    private const string Secret = "bft_secret-for-the-tests-0123456789";
    private static readonly TrackingToken Token = new(Secret);
    private static readonly Guid Game = Guid.Parse(EventId);
    private static readonly JsonElement Poly = JsonDocument.Parse(Polygon).RootElement.Clone();

    private sealed record Case(string Name, string Route, int Status, string? Response, string[]? BodyFields,
        Func<ITrackingApi, Task> Call, string? Meta = null);

    private static string[] Fields(params string[] f) => f;

    /// <summary>One case per interface method. The name is the method's name.</summary>
    private static readonly Case[] CaseList =
    [
        new(nameof(ITrackingApi.CreateEventAsync), "POST events", 201, Created, Fields("name", "location", "startsAt", "sessionCount", "centerLatE7", "centerLonE7", "callsign"),
            async api => { var r = await api.CreateEventAsync(Token, new("OP: KESTREL RIDGE", "Kestrel Ranch", DateTimeOffset.Parse("2026-12-12T15:00:00Z"), 1, 302500000, -977500000, "BARON"), default);
                r.Id.Should().Be(Game); r.WireId.Should().Be(3); r.MyWireId.Should().Be(1); r.MyCallsign.Should().Be("BARON"); r.State.Should().Be("Scheduled"); r.Center!.LatE7.Should().Be(302500000); }),
        new(nameof(ITrackingApi.EditEventAsync), $"PUT events/{EventId}", 200, Summary, Fields("name", "location", "startsAt", "sessionCount"),
            async api => { var r = await api.EditEventAsync(Token, Game, new("OP: KESTREL RIDGE II", null, DateTimeOffset.Parse("2026-12-12T15:00:00Z"), null), default);
                r.Name.Should().Be("OP: KESTREL RIDGE II"); r.MemberCount.Should().Be(12); }),
        new(nameof(ITrackingApi.GetEventAsync), $"GET events/{EventId}", 200, Detail, null,
            async api => { var r = await api.GetEventAsync(Token, Game, default);
                r.Members.Should().ContainSingle().Which.Role.Should().Be("FactionLeader"); r.Boundary!.Value.GetProperty("type").GetString().Should().Be("Polygon"); r.Grid.Mode.Should().Be("Military"); r.Basemap.Should().BeNull(); }),
        new(nameof(ITrackingApi.GetMineAsync), "GET events/mine?include=removed", 200, Mine, null,
            async api => { var r = await api.GetMineAsync(Token, true, default);
                r.Should().HaveCount(2); r[0].OwnerIsMe.Should().BeTrue(); r[0].Role.Should().Be("FactionLeader"); r[1].OwnerIsMe.Should().BeFalse(); r[1].State.Should().Be("Ended"); }),
        new(nameof(ITrackingApi.EndEventAsync), $"POST events/{EventId}/end", 200, """{"id":"7b1f6a52-4a9e-4d1d-9a3e-0c6f1f0a1001","state":"Ended"}""", null,
            api => api.EndEventAsync(Token, Game, default)),
        new(nameof(ITrackingApi.AddUnitAsync), $"POST events/{EventId}/units", 201, Unit, Fields("name", "kind", "parentUnitWireId"),
            async api => { var r = await api.AddUnitAsync(Token, Game, "1st Platoon", "Platoon", null, default); r.WireId.Should().Be(1); r.Kind.Should().Be("Platoon"); r.ParentUnitWireId.Should().BeNull(); }),
        new(nameof(ITrackingApi.RenameUnitAsync), $"PUT events/{EventId}/units/2", 200, Unit, Fields("name"),
            async api => { var r = await api.RenameUnitAsync(Token, Game, 2, "1-1 Viper II", default); r.WireId.Should().Be(1); }, Meta: MetaWithRename),
        new(nameof(ITrackingApi.ListUnitsAsync), $"GET events/{EventId}/units", 200, UnitList, null,
            async api => { var r = await api.ListUnitsAsync(Token, Game, default); r.Should().HaveCount(2); r[1].ParentUnitWireId.Should().Be(1); }),
        new(nameof(ITrackingApi.ImportRosterAsync), $"POST events/{EventId}/roster", 200, RosterResult, Fields("rows"),
            async api => { var r = await api.ImportRosterAsync(Token, Game, [new("dana@example.com", "VIPER", "1st Platoon / 1-1", "SquadLeader", 3)], default);
                r.Added.Should().Be(2); r.Total.Should().Be(4); r.UnitsCreated.Should().Be(2); r.Errors.Should().ContainSingle().Which.Issue.Should().Contain("cannot contain '@'"); }),
        new(nameof(ITrackingApi.GetRosterAsync), $"GET events/{EventId}/roster", 200, MemberList, null,
            async api => { var r = await api.GetRosterAsync(Token, Game, default); r.Should().ContainSingle().Which.Callsign.Should().Be("BARON"); }),
        new(nameof(ITrackingApi.RevokeMemberAsync), $"POST events/{EventId}/members/4/revoke", 200, Revoked, Fields("reason"),
            async api => { var r = await api.RevokeMemberAsync(Token, Game, 4, "Left the side", default); r.WireId.Should().Be(4); r.Reason.Should().Be("Left the side"); }),
        new(nameof(ITrackingApi.UnrevokeMemberAsync), $"POST events/{EventId}/members/4/unrevoke", 200, "{}", null,
            api => api.UnrevokeMemberAsync(Token, Game, 4, default)),
        new(nameof(ITrackingApi.SetMemberRoleAsync), $"PUT events/{EventId}/members/4/role", 200, "{}", Fields("role"),
            api => api.SetMemberRoleAsync(Token, Game, 4, "SquadLeader", default), Meta: MetaWithMembersRole),
        new(nameof(ITrackingApi.GetAoConfigAsync), $"GET events/{EventId}/ao-config", 200, AoConfig, null,
            async api => { var r = await api.GetAoConfigAsync(Token, Game, default); r.Boundary!.Value.GetProperty("type").GetString().Should().Be("Polygon"); r.Grid.CellMeters.Should().Be(100); }),
        new(nameof(ITrackingApi.SetBoundaryAsync), $"PUT events/{EventId}/boundary", 200, AoConfig, Fields("type", "coordinates"),
            async api => { var r = await api.SetBoundaryAsync(Token, Game, Poly, default); r.Boundary.Should().NotBeNull(); }),
        new(nameof(ITrackingApi.SetGridAsync), $"PUT events/{EventId}/grid", 200, AoConfig, Fields("mode", "cellMeters", "originLatE7", "originLonE7", "labelPlacement", "labelSize", "lineWidthPx", "lineOpacityPct", "lineColor"),
            async api => { var r = await api.SetGridAsync(Token, Game, new("Military", 100), default); r.Grid.Mode.Should().Be("Military"); }),
        new(nameof(ITrackingApi.SetBasemapAsync), $"PUT events/{EventId}/basemap", 200, AoConfigWithBasemap, Fields("name", "tileUrl", "attribution", "minZoom", "maxZoom", "attested"),
            async api => { var r = await api.SetBasemapAsync(Token, Game, new("Drone survey", "https://tiles.example.com/{z}/{x}/{y}.png", "Raven", 13, 18, true), default);
                r.Basemap!.Name.Should().Be("Drone survey"); r.Basemap.MaxZoom.Should().Be(18); r.Basemap.AttestedAt.Should().NotBeNull(); }),
        new(nameof(ITrackingApi.CreatePoiAsync), $"POST events/{EventId}/pois", 201, Poi, Fields("icon", "color", "latE7", "lonE7", "radiusM", "audienceScope", "audienceUnitWireId", "objective", "expireT", "authorWireId", "name", "affiliation"),
            async api => { var r = await api.CreatePoiAsync(Token, Game, new("Objective", 0xC0392B, 302515000, -977470000, 0, "Faction", null, true, 0, 1, "CP1"), default);
                r.WireId.Should().Be(1); r.Audience.Scope.Should().Be("Faction"); r.Objective.Should().BeTrue(); }),
        new(nameof(ITrackingApi.ListPoisAsync), $"GET events/{EventId}/pois?asMember=1", 200, PoiList, null,
            async api => { var r = await api.ListPoisAsync(Token, Game, 1, default); r.AsMember.Should().Be(1); r.Pois.Should().ContainSingle().Which.Name.Should().Be("CP1"); }),
        new(nameof(ITrackingApi.CreateZoneAsync), $"POST events/{EventId}/zones", 201, Zone, Fields("type", "polygon", "fillColorRgb", "fillOpacityPct", "label"),
            async api => { var r = await api.CreateZoneAsync(Token, Game, new("Spawn", Poly, null, null, "Raven spawn"), default); r.Type.Should().Be("Spawn"); r.Label.Should().Be("Raven spawn"); r.Id.Should().NotBeEmpty(); }),
        new(nameof(ITrackingApi.ListZonesAsync), $"GET events/{EventId}/zones", 200, ZoneList, null,
            async api => { var r = await api.ListZonesAsync(Token, Game, default); r.Zones.Should().ContainSingle().Which.FillOpacityPct.Should().Be(25); }),
        new(nameof(ITrackingApi.CreateOrderAsync), $"POST events/{EventId}/orders", 201, Order, Fields("text", "audienceScope", "audienceUnitWireId", "authorWireId", "poiWireId", "expireT", "clientId"),
            async api => { var r = await api.CreateOrderAsync(Token, Game, new("Download the event map before you drive out.", "Faction", null, 1, null, 0, "send-7b1f-first-order"), default);
                r.WireId.Should().Be(1); r.Text.Should().StartWith("Download the event map"); }),
        new(nameof(ITrackingApi.CreateJoinCodeAsync), $"POST events/{EventId}/join-codes", 200, JoinCode, Fields("kind", "maxUses", "role", "unitId"),
            async api => { var r = await api.CreateJoinCodeAsync(Token, Game, new("invite", 300), default);
                r.Code.Should().Be("K7PQ-92XM"); r.Kind.Should().Be("invite"); r.MaxUses.Should().Be(300); }),
        new(nameof(ITrackingApi.ListJoinCodesAsync), $"GET events/{EventId}/join-codes", 200,
            """[{"id":"5e1f6a52-4a9e-4d1d-9a3e-0c6f1f0a4004","hint":"…92XM","role":"Soldier","unitId":null,"expiresAt":"2026-12-13T15:00:00Z","maxUses":300,"uses":22,"usesRemaining":278,"revokedAt":null,"usable":true,"kind":"invite"}]""", null,
            async api => { var r = await api.ListJoinCodesAsync(Token, Game, default);
                r.Should().ContainSingle(); r[0].Uses.Should().Be(22); r[0].MaxUses.Should().Be(300); r[0].Hint.Should().Be("…92XM"); r[0].Usable.Should().BeTrue(); }),
        new(nameof(ITrackingApi.RevokeJoinCodeAsync), "DELETE join-codes/5e1f6a52-4a9e-4d1d-9a3e-0c6f1f0a4004", 204, null, null,
            api => api.RevokeJoinCodeAsync(Token, Guid.Parse("5e1f6a52-4a9e-4d1d-9a3e-0c6f1f0a4004"), default)),
        new(nameof(ITrackingApi.PutBriefingAsync), $"PUT events/{EventId}/briefing", 200, BriefingVersion, Fields("sections", "fileIds"),
            async api => { var r = await api.PutBriefingAsync(Token, Game, [new("Situation", "Hold the ridge.", "all")], [], default); r.Version.Should().Be(1); }, Meta: MetaWithBriefing),
        new(nameof(ITrackingApi.UploadBriefingFileAsync), $"POST events/{EventId}/briefing/files", 201, BriefingFile, null,
            async api => { var r = await api.UploadBriefingFileAsync(Token, Game, "map.pdf", "application/pdf", [1, 2, 3, 4], default); r.Name.Should().Be("map.pdf"); r.Sha256.Should().Be("abc123"); }, Meta: MetaWithBriefing),
        new(nameof(ITrackingApi.CreateApiTokenAsync), "POST auth/tokens", 201, ApiTokenMade, Fields("name", "scope"),
            async api => { var r = await api.CreateApiTokenAsync(Token, "BLUFOR Planning: Task Force Raven · OP: KESTREL RIDGE", "write", default);
                r.Id.Should().Be(Guid.Parse(ApiTokenId)); r.Scope.Should().Be("write"); r.Hint.Should().Be("cdef");
                r.Token.Bearer.Should().Be(ApiTokenSecret); r.ToString().Should().NotContain("bft_").And.NotContain(ApiTokenSecret); }),
        new(nameof(ITrackingApi.ListApiTokensAsync), "GET auth/tokens", 200, ApiTokenList, null,
            async api => { var r = await api.ListApiTokensAsync(Token, default); r.Should().ContainSingle().Which.RevokedAt.Should().BeNull(); }),
        new(nameof(ITrackingApi.RevokeApiTokenAsync), $"DELETE auth/tokens/{ApiTokenId}", 204, null, null,
            api => api.RevokeApiTokenAsync(Token, Guid.Parse(ApiTokenId), default)),
        new(nameof(ITrackingApi.ReadMetaAsync), "GET meta", 200, Meta, null,
            async api => { var r = await api.ReadMetaAsync(default); r!.ApiVersion.Should().Be("1.0.3"); r.Features.Should().Contain("me"); }),
    ];

    public static IEnumerable<object[]> Cases() => CaseList.Select(c => new object[] { c.Name });

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Each_call_sends_the_right_request_and_reads_the_answer(string name)
    {
        Case c = CaseList.Single(x => x.Name == name);
        var server = new FakeTrackingApiServer().On(c.Route, c.Status, c.Response);
        if (c.Meta is not null) server.On("GET meta", 200, c.Meta);
        (TrackingApiClient client, _) = server.Client();

        await c.Call(client);

        SeenRequest seen = server.Requests.Single(r => $"{r.Method} {r.PathAndQuery.TrimStart('/')}" == c.Route);
        server.Unexpected.Should().BeEmpty();
        if (name != nameof(ITrackingApi.ReadMetaAsync)) seen.Authorization.Should().Be($"Bearer {Secret}");
        if (c.BodyFields is not null)
        {
            using JsonDocument body = JsonDocument.Parse(seen.Body!);
            body.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(c.BodyFields, $"{name} sends exactly these fields");
        }
        else if (seen.Method is "GET" or "DELETE") seen.Body.Should().BeNull();
    }

    [Fact]
    public void Every_method_of_the_client_has_a_contract_case()
    {
        string[] methods = typeof(ITrackingApi).GetMethods(BindingFlags.Public | BindingFlags.Instance).Select(m => m.Name).OrderBy(n => n).ToArray();
        methods.Length.Should().BeGreaterThan(20, "the interface was read, not empty");
        CaseList.Select(c => c.Name).OrderBy(n => n).Should().Equal(methods);
    }

    [Fact]
    public async Task A_role_change_on_a_Tracking_without_the_route_is_refused_before_it_is_sent_and_a_bad_role_sends_nothing()
    {
        // No members.role in /meta: the refusal is "not supported", and the PUT is never made.
        var old = new FakeTrackingApiServer().On("GET meta", 200, MetaWithRename);
        (TrackingApiClient client, _) = old.Client();
        await FluentActions.Awaiting(() => client.SetMemberRoleAsync(Token, Game, 4, "SquadLeader", default)).Should().ThrowAsync<TrackingFeatureMissingException>();
        old.Requests.Should().NotContain(r => r.Method == "PUT");

        // Control: with the feature listed the same call goes out.
        var current = new FakeTrackingApiServer().On("GET meta", 200, MetaWithMembersRole).On($"PUT events/{EventId}/members/4/role", 200, "{}");
        (TrackingApiClient ok, _) = current.Client();
        await ok.SetMemberRoleAsync(Token, Game, 4, "SquadLeader", default);
        current.Requests.Should().Contain(r => r.Method == "PUT");

        (await CapAsync(new FakeTrackingApiServer(), api => api.SetMemberRoleAsync(Token, Game, 4, "General", default))).Violations.Should().ContainSingle().Which.Field.Should().Be("role");
    }

    // ── The caps: caught before anything is sent ───────────────────────────────────────────────

    private static async Task<TrackingCapException> CapAsync(FakeTrackingApiServer server, Func<ITrackingApi, Task> call)
    {
        (TrackingApiClient client, _) = server.Client();
        var ex = (await FluentActions.Awaiting(() => call(client)).Should().ThrowAsync<TrackingCapException>()).Which;
        server.Requests.Should().BeEmpty("a refused value must send nothing");
        return ex;
    }

    [Fact]
    public async Task One_unit_label_over_32_characters_stops_the_whole_roster_before_it_is_sent()
    {
        string tooLong = new('x', 33);
        TrackingRosterRow Good(int i, string? unit = "1st Platoon") => new($"p{i}@example.com", $"CALL{i}", unit, "Soldier");

        TrackingCapException ex = await CapAsync(new FakeTrackingApiServer(),
            api => api.ImportRosterAsync(Token, Game, [Good(0), Good(1, tooLong), Good(2)], default));
        ex.Violations.Should().ContainSingle().Which.Field.Should().Be("rows[1].unit");
        ex.Violations[0].Limit.Should().Be(32);
        ex.Message.Should().Contain("rows[1].unit");

        // Control: a label of exactly 32 goes.
        var ok = new FakeTrackingApiServer().On($"POST events/{EventId}/roster", 200, RosterResult);
        (TrackingApiClient client, _) = ok.Client();
        await client.ImportRosterAsync(Token, Game, [Good(0, new string('x', 32))], default);
        ok.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task Roster_rows_with_a_bad_email_callsign_or_role_are_all_reported_at_once()
    {
        TrackingCapException ex = await CapAsync(new FakeTrackingApiServer(), api => api.ImportRosterAsync(Token, Game,
        [
            new("not-an-email", "OK", null, "Soldier"),
            new("a@example.com", "jane@gmail.com", null, "Soldier"),
            new("b@example.com", "Жуков", null, "Soldier"),
            new("c@example.com", new string('c', 33), null, "Soldier"),
            new("d@example.com", "FINE", null, "Captain"),
        ], default));
        ex.Violations.Select(v => v.Field).Should().Equal("rows[0].email", "rows[1].callsign", "rows[2].callsign", "rows[3].callsign", "rows[4].role");
    }

    [Theory]
    [InlineData("VIPER", true)]
    [InlineData("Señor", true)]      // Latin-1: n with a tilde is code point 241
    [InlineData("ÿ", true)]          // the last Latin-1 character, 255
    [InlineData("Ā", false)]         // 256, the first one outside
    [InlineData("a@b", false)]
    [InlineData("", false)]
    [InlineData("tab\there", false)]
    public void A_callsign_follows_Trackings_rule(string callsign, bool ok) =>
        (TrackingCaps.Callsign("callsign", callsign) is null).Should().Be(ok);

    [Fact]
    public async Task Names_labels_and_texts_stop_at_Trackings_limits_and_not_before()
    {
        static string N(int n) => new('n', n);
        var cases = new (string Field, Func<ITrackingApi, int, Task> Call, int Fits)[]
        {
            ("name", (api, n) => api.CreateEventAsync(Token, new(N(n), null, DateTimeOffset.UnixEpoch), default), TrackingCaps.EventNameMax),
            ("location", (api, n) => api.CreateEventAsync(Token, new("Game", N(n), DateTimeOffset.UnixEpoch), default), TrackingCaps.LocationMax),
            ("name", (api, n) => api.AddUnitAsync(Token, Game, N(n), "Platoon", null, default), TrackingCaps.UnitNameMax),
            ("name", (api, n) => api.CreatePoiAsync(Token, Game, new("Rally", 1, 1, 1, 0, "Faction", null, false, 0, 1, N(n)), default), TrackingCaps.LabelMax),
            ("label", (api, n) => api.CreateZoneAsync(Token, Game, new("Spawn", Poly, null, null, N(n)), default), TrackingCaps.LabelMax),
            ("text", (api, n) => api.CreateOrderAsync(Token, Game, new(N(n), "Faction", null, 1), default), TrackingCaps.OrderTextMax),
        };
        foreach ((string field, Func<ITrackingApi, int, Task> call, int fits) in cases)
        {
            TrackingCapException ex = await CapAsync(new FakeTrackingApiServer(), api => call(api, fits + 1));
            ex.Violations.Should().ContainSingle().Which.Field.Should().Be(field);
            ex.Violations[0].Limit.Should().Be(fits);

            // Control: exactly the limit is sent. The fake has no answer for the route, so the call
            // fails, but only AFTER the request went out.
            var server = new FakeTrackingApiServer();
            (TrackingApiClient client, _) = server.Client(attempts: 1);
            await FluentActions.Awaiting(() => call(client, fits)).Should().ThrowAsync<TrackingUnavailableException>();
            server.Requests.Should().NotBeEmpty($"{field} of {fits} characters is allowed");
        }
    }

    [Fact]
    public async Task Other_rules_are_checked_too()
    {
        static async Task<CapViolation> One(Func<ITrackingApi, Task> call) => (await CapAsync(new FakeTrackingApiServer(), call)).Violations.Single();
        (await One(api => api.CreateEventAsync(Token, new("Game", null, new DateTimeOffset(2100, 1, 1, 0, 0, 0, TimeSpan.Zero)), default))).Field.Should().Be("startsAt");
        (await One(api => api.CreateEventAsync(Token, new("  ", null, DateTimeOffset.UnixEpoch), default))).Message.Should().Contain("name");
        (await One(api => api.AddUnitAsync(Token, Game, "Alpha", "Company", null, default))).Field.Should().Be("kind");
        (await One(api => api.CreateOrderAsync(Token, Game, new("Go", "Squad", null, 1), default))).Field.Should().Be("audienceUnitWireId");
        (await One(api => api.CreateOrderAsync(Token, Game, new("Go", "Faction", null, 1, null, 0, new string('c', 65)), default))).Field.Should().Be("clientId");
        (await One(api => api.CreateJoinCodeAsync(Token, Game, new("invite", 301), default))).Field.Should().Be("maxUses");
        (await One(api => api.CreateJoinCodeAsync(Token, Game, new("invite", 0), default))).Field.Should().Be("maxUses");
        (await One(api => api.CreateJoinCodeAsync(Token, Game, new("walkup"), default))).Field.Should().Be("kind");
        (await One(api => api.EditEventAsync(Token, Game, new(SessionCount: 0), default))).Field.Should().Be("sessionCount");
        (await One(api => api.PutBriefingAsync(Token, Game, [new("", "x")], [], default))).Field.Should().Be("sections[0].title");
        (await One(api => api.PutBriefingAsync(Token, Game, [new("T", new string('b', 50_001))], [], default))).Field.Should().Be("sections[0].bodyMarkdown");
        (await One(api => api.UploadBriefingFileAsync(Token, Game, "big.pdf", "application/pdf", new byte[25 * 1024 * 1024 + 1], default))).Field.Should().Be("file");
    }

    // ── Retry, errors and the token ────────────────────────────────────────────────────────────

    private static CreateTrackingEvent NewGame() => new("OP: KESTREL RIDGE", null, DateTimeOffset.Parse("2026-12-12T15:00:00Z"));

    [Fact]
    public async Task Create_event_retries_a_500_and_then_succeeds()
    {
        var server = new FakeTrackingApiServer().On("POST events", 500).On("POST events", 500).On("POST events", 201, Created);
        (TrackingApiClient client, _) = server.Client();
        TrackingEventCreated made = await client.CreateEventAsync(Token, NewGame(), default);
        made.WireId.Should().Be(3);
        server.Requests.Count(r => r.Method == "POST").Should().Be(3);
    }

    [Fact]
    public async Task Create_event_gives_up_after_three_500s_and_says_Tracking_is_unavailable()
    {
        var server = new FakeTrackingApiServer().On("POST events", 500);
        (TrackingApiClient client, _) = server.Client();
        await FluentActions.Awaiting(() => client.CreateEventAsync(Token, NewGame(), default)).Should().ThrowAsync<TrackingUnavailableException>();
        server.Requests.Count.Should().Be(3);
    }

    [Fact]
    public async Task Create_event_does_not_retry_a_refusal_or_a_dropped_connection()
    {
        // A 400 is an answer: retrying it cannot change it.
        var refused = new FakeTrackingApiServer().On("POST events", 400, """{"error":"Give the game a name.","reason":"nameBlank"}""");
        (TrackingApiClient c1, _) = refused.Client();
        var ex = (await FluentActions.Awaiting(() => c1.CreateEventAsync(Token, NewGame(), default)).Should().ThrowAsync<TrackingApiException>()).Which;
        (ex.Status, ex.Reason).Should().Be((400, "nameBlank"));
        refused.Requests.Should().ContainSingle();

        // A dropped connection may have committed, so a second POST could make a second game.
        var dropped = new FakeTrackingApiServer { Drop = true };
        (TrackingApiClient c2, _) = dropped.Client();
        await FluentActions.Awaiting(() => c2.CreateEventAsync(Token, NewGame(), default)).Should().ThrowAsync<TrackingUnavailableException>();
        dropped.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task No_other_call_retries_a_500()
    {
        var server = new FakeTrackingApiServer().On($"POST events/{EventId}/units", 500);
        (TrackingApiClient client, _) = server.Client();
        await FluentActions.Awaiting(() => client.AddUnitAsync(Token, Game, "1st Platoon", "Platoon", null, default)).Should().ThrowAsync<TrackingUnavailableException>();
        server.Requests.Should().ContainSingle("units have no idempotency key: the send job reads back, then decides");
    }

    [Theory]
    [InlineData(401, null, "unauthorized")]
    [InlineData(403, null, "forbidden")]
    [InlineData(404, null, "notFound")]
    [InlineData(403, "roleTooHigh", "roleTooHigh")]
    [InlineData(409, "ended", "ended")]
    public async Task A_refusal_carries_its_status_and_Trackings_reason(int status, string? reason, string expected)
    {
        string body = reason is null ? """{"error":"No."}""" : $$"""{"error":"No.","reason":"{{reason}}"}""";
        var server = new FakeTrackingApiServer().On($"GET events/{EventId}/units", status, body);
        (TrackingApiClient client, _) = server.Client();
        var ex = (await FluentActions.Awaiting(() => client.ListUnitsAsync(Token, Game, default)).Should().ThrowAsync<TrackingApiException>()).Which;
        (ex.Status, ex.Reason, ex.Message).Should().Be((status, expected, "No."));
        ex.Message.Should().NotContain(Secret);
    }

    [Fact]
    public async Task A_refusal_with_no_body_still_has_a_status()
    {
        var server = new FakeTrackingApiServer().On($"GET events/{EventId}/units", 401);
        (TrackingApiClient client, _) = server.Client();
        var ex = (await FluentActions.Awaiting(() => client.ListUnitsAsync(Token, Game, default)).Should().ThrowAsync<TrackingApiException>()).Which;
        (ex.Status, ex.Reason).Should().Be((401, "unauthorized"));
    }

    [Fact]
    public async Task An_unreadable_answer_is_unavailable_not_a_crash()
    {
        var server = new FakeTrackingApiServer().On($"GET events/{EventId}/units", 200, "<html>captive portal</html>");
        (TrackingApiClient client, _) = server.Client();
        await FluentActions.Awaiting(() => client.ListUnitsAsync(Token, Game, default)).Should().ThrowAsync<TrackingUnavailableException>();
    }

    [Fact]
    public async Task The_briefing_needs_the_feature_and_the_two_failures_say_different_things()
    {
        // Tracking answered /meta without events.briefing: not supported, and nothing was sent to the game.
        var old = new FakeTrackingApiServer().On("GET meta", 200, Meta);
        (TrackingApiClient c1, _) = old.Client();
        var missing = (await FluentActions.Awaiting(() => c1.PutBriefingAsync(Token, Game, [new("Situation", "Hold.")], [], default)).Should().ThrowAsync<TrackingFeatureMissingException>()).Which;
        missing.Feature.Should().Be("events.briefing");
        old.Requests.Should().OnlyContain(r => r.PathAndQuery == "/meta");

        // /meta could not be asked: unavailable, which is something to retry.
        var down = new FakeTrackingApiServer().On("GET meta", 503);
        (TrackingApiClient c2, _) = down.Client();
        await FluentActions.Awaiting(() => c2.PutBriefingAsync(Token, Game, [new("Situation", "Hold.")], [], default)).Should().ThrowAsync<TrackingUnavailableException>();
        down.Requests.Should().OnlyContain(r => r.PathAndQuery == "/meta");
    }

    [Fact]
    public async Task Trackings_fifty_token_refusal_becomes_the_reason_tokenLimit()
    {
        var server = new FakeTrackingApiServer().On("POST auth/tokens", 400, """{"error":"you already have 50 active tokens; revoke one first"}""");
        (TrackingApiClient client, _) = server.Client();
        var ex = (await FluentActions.Awaiting(() => client.CreateApiTokenAsync(Token, "Name", "write", default)).Should().ThrowAsync<TrackingApiException>()).Which;
        (ex.Status, ex.Reason).Should().Be((400, "tokenLimit"));

        // A different 400 keeps no such reason.
        var other = new FakeTrackingApiServer().On("POST auth/tokens", 400, """{"error":"scope must be \"read\" or \"write\""}""");
        (TrackingApiClient c2, _) = other.Client();
        var ex2 = (await FluentActions.Awaiting(() => c2.CreateApiTokenAsync(Token, "Name", "write", default)).Should().ThrowAsync<TrackingApiException>()).Which;
        ex2.Reason.Should().BeNull();
    }

    [Fact]
    public async Task A_token_name_over_100_characters_or_a_bad_scope_sends_nothing()
    {
        (await CapAsync(new FakeTrackingApiServer(), api => api.CreateApiTokenAsync(Token, new string('n', 101), "write", default))).Violations.Single().Field.Should().Be("name");
        (await CapAsync(new FakeTrackingApiServer(), api => api.CreateApiTokenAsync(Token, "Name", "admin", default))).Violations.Single().Field.Should().Be("scope");
    }

    [Fact]
    public void A_token_cannot_be_serialized_either()
    {
        new Action(() => JsonSerializer.Serialize(Token)).Should().Throw<NotSupportedException>();
        new Action(() => JsonSerializer.Serialize(new { token = Token })).Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void A_token_cannot_be_printed_by_accident()
    {
        Token.ToString().Should().Be("[Tracking token]");
        $"{Token}".Should().NotContain("secret");
        string.Format("{0}", Token).Should().NotContain(Secret);
        new Action(() => _ = new TrackingToken(" ")).Should().Throw<ArgumentException>();
        new Action(() => _ = default(TrackingToken).Bearer).Should().Throw<InvalidOperationException>();
    }
}

/// <summary>The client is registered, and an unreachable Tracking is "unavailable", not a crash (#1048).</summary>
public class TrackingApiRegistrationTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    public Task InitializeAsync() { _f = new PlanningApiFactory(pg.ConnectionString); return Task.CompletedTask; }
    public async Task DisposeAsync() => await _f.DisposeAsync();

    [Fact]
    public async Task The_client_comes_from_the_container_and_reports_an_unreachable_Tracking()
    {
        using IServiceScope scope = _f.Services.CreateScope();
        ITrackingApi api = scope.ServiceProvider.GetRequiredService<ITrackingApi>();
        api.Should().BeOfType<TrackingApiClient>();
        // The test host points Tracking:BaseUrl at 127.0.0.1:1, where nothing listens.
        await FluentActions.Awaiting(() => api.GetMineAsync(new TrackingToken("bft_x"), false, default)).Should().ThrowAsync<TrackingUnavailableException>();
    }
}
