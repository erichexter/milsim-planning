using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Send;
using MilsimPlanning.Api.Tests.Send;

namespace MilsimPlanning.TrackingContract.Tests;

/// <summary>One call Planning made, and the raw answer it got.</summary>
public sealed record Seen(string Name, Type Reads, string Route, int Status, JsonElement? Body);

/// <summary>Writes down each answer before the client parses it, so the test sees the bytes and not the client's view.</summary>
public sealed class RecordingHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    public (string Route, int Status, JsonElement? Body)? Last { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        HttpResponseMessage res = await base.SendAsync(request, ct);
        string text = await res.Content.ReadAsStringAsync(ct);
        JsonElement? body = null;
        try { if (text.Length > 0) body = JsonDocument.Parse(text).RootElement.Clone(); } catch (JsonException) { }
        string path = request.RequestUri!.AbsolutePath.TrimStart('/');
        path = System.Text.RegularExpressions.Regex.Replace(path, "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}", "{id}");
        path = System.Text.RegularExpressions.Regex.Replace(path, "/\\d+(?=/|$)", "/{n}");
        Last = ($"{request.Method.Method} {path}", (int)res.StatusCode, body);
        return res;
    }
}

/// <summary>
/// ONE run of the Planning to Tracking calls (#1306), through Planning's real <see cref="TrackingApiClient"/>.
/// The same method runs against the real server and against the fake, so the two answers can be compared
/// call by call. The order follows a real send: game, units, roster with a co-leader, a rename, map,
/// points and zones, the first order, a walk-up code, then the reads the game-day views use (G03, G05, G06).
/// </summary>
public static class Scenario
{
    /// <summary>The first start is 2027-06-05 14:00Z; the move is exactly one week later.</summary>
    public static readonly DateTimeOffset MovedStart = new(2027, 6, 12, 14, 0, 0, TimeSpan.Zero);

    /// <summary>T2: the game runs 30 hours. The end moves with the start, as SendJobExecutor.StartUpdateAsync sends it.</summary>
    public static readonly DateTimeOffset MovedEnd = MovedStart.AddHours(30);
    public const string Zone = "America/Chicago";

    /// <summary>#1384: the start of a game made in Tracking before the send, with no end and no zone.</summary>
    public static readonly DateTimeOffset OwnedStart = new(2027, 7, 10, 12, 0, 0, TimeSpan.Zero);

    /// <summary>T3: the link back to the plan. The URL has the one prefix Tracking accepts.</summary>
    public static readonly TrackingPlanningLink Link = new(Guid.Parse("7c1d2e3f-4a5b-4c6d-8e9f-0a1b2c3d4e5f"),
        "https://blufor.hexception.com/plan/plans/7c1d2e3f-4a5b-4c6d-8e9f-0a1b2c3d4e5f", "Task Force Raven", "OP: CONTRACT NIGHT");

    public static async Task<List<Seen>> RunAsync(HttpMessageHandler transport, string token, string senderEmail, bool real)
    {
        var rec = new RecordingHandler(transport);
        var http = new HttpClient(rec, disposeHandler: false) { BaseAddress = new Uri("http://tracking.test/") };
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Tracking:BaseUrl"] = "http://tracking.test/" }).Build();
        var meta = new TrackingMeta(new Factory(rec), config, new MemoryCache(new MemoryCacheOptions()));
        var client = new TrackingApiClient(http, meta, new TrackingApiOptions { CreateEventAttempts = 1, RetryDelay = TimeSpan.Zero });
        var t = new TrackingToken(token);
        CancellationToken ct = CancellationToken.None;
        var seen = new List<Seen>();

        async Task<T> Call<T>(string name, Func<Task<T>> go)
        {
            try
            {
                T r = await go();
                seen.Add(new Seen(name, typeof(T), rec.Last!.Value.Route, rec.Last.Value.Status, rec.Last.Value.Body));
                return r;
            }
            catch (Exception ex) when (ex is not TrackingCapException)
            {
                throw new InvalidOperationException($"The {(real ? "real" : "fake")} Tracking did not accept '{name}': {ex.Message}", ex);
            }
        }
        async Task Call0(string name, Func<Task> go) => await Call<object?>(name, async () => { await go(); return null; });

        var meta0 = await Call("meta", () => client.ReadMetaAsync(ct));
        var startsAt = new DateTimeOffset(2027, 6, 5, 14, 0, 0, TimeSpan.Zero);
        var game = await Call("game create", () => client.CreateEventAsync(t,
            new CreateTrackingEvent("Contract Night", "Test field", startsAt, 1, 300000000, -970000000, "BARON",
                startsAt.AddHours(30), Zone, Link), ct));
        Guid id = game.Id;

        var platoon = await Call("unit create platoon", () => client.AddUnitAsync(t, id, "1st Platoon", "Platoon", null, ct));
        var squad = await Call("unit create squad", () => client.AddUnitAsync(t, id, "Alpha", "Squad", platoon.WireId, ct));

        var roster = await Call("roster send", () => client.ImportRosterAsync(t, id, [
            new TrackingRosterRow("co.leader@example.com", "VIPER", null, "FactionLeader"),
            new TrackingRosterRow("pl@example.com", "HAWK", "1st Platoon", "PlatoonLeader"),
            new TrackingRosterRow("p1@example.com", "RAVEN", "1st Platoon/Alpha", "Soldier"),
            new TrackingRosterRow("p2@example.com", "WOLF", "1st Platoon/Alpha", "Soldier"),
        ], ct));

        await Call("unit rename", () => client.RenameUnitAsync(t, id, platoon.WireId, "1st Platoon (Blue)", ct));

        JsonElement boundary = JsonDocument.Parse("""{"type":"Polygon","coordinates":[[[-97.0,30.0],[-96.99,30.0],[-96.99,30.01],[-97.0,30.01],[-97.0,30.0]]]}""").RootElement.Clone();
        await Call("map boundary", () => client.SetBoundaryAsync(t, id, boundary, ct));
        await Call("map grid", () => client.SetGridAsync(t, id, new TrackingGrid("Military", 100, 300000000, -970000000, "Cell", "Medium", 2, 55, "white"), ct));
        await Call("map base layer", () => client.SetBasemapAsync(t, id,
            new TrackingBasemap("Imagery", "https://tiles.hexception.com/{z}/{x}/{y}.png", "Test", 0, 18, true), ct));

        var members = await Call("roster read", () => client.GetRosterAsync(t, id, ct));
        uint owner = game.MyWireId;
        await Call("points send", () => client.CreatePoiAsync(t, id,
            new CreateTrackingPoi("Rally", 0x22c55e, 300000000, -970000000, 25, "Faction", null, true, 0, owner, "Rally point"), ct));
        await Call("zones send", () => client.CreateZoneAsync(t, id,
            new CreateTrackingZone("NoFire", JsonDocument.Parse("""{"type":"Polygon","coordinates":[[[-97.0,30.0],[-96.995,30.0],[-96.995,30.005],[-97.0,30.0]]]}""").RootElement.Clone(), 0xff0000, 30, "Safe zone"), ct));
        await Call("first order", () => client.CreateOrderAsync(t, id,
            new CreateTrackingOrder("Download the map before you go.", "Faction", null, owner, null, 0, "contract-1"), ct));
        await Call("walk-up join link", () => client.CreateJoinCodeAsync(t, id, new CreateTrackingJoinCode("invite", 5), ct));

        // T1, the Event briefing, as SendJobExecutor.BriefingAsync sends it: upload each file, then put one version that names them.
        var file = await Call("briefing file", () => client.UploadBriefingFileAsync(t, id, "orders.pdf", "application/pdf", "%PDF-1.4 contract"u8.ToArray(), ct));
        await Call("briefing put", () => client.PutBriefingAsync(t, id,
            [new BriefingSection("Situation", "Hold the ridge.", "all"), new BriefingSection("Leaders", "Rally at CP2.", "leaders")], [file.Id], ct));
        // Planning has no read call for the briefing. The phones read it here, so this read is by hand, as the owner.
        var brief = new HttpRequestMessage(HttpMethod.Get, $"events/{id}/briefing");
        brief.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        (await http.SendAsync(brief, ct)).EnsureSuccessStatusCode();
        seen.Add(new Seen("read briefing", typeof(JsonElement), rec.Last!.Value.Route, rec.Last.Value.Status, rec.Last.Value.Body));

        // #1311: the leader moves the game one week. Tracking moves the live walk-up code with it, so the code must not die before the game.
        await Call("move start", () => client.EditEventAsync(t, id, new EditTrackingEvent(StartsAt: MovedStart, EndsAt: MovedEnd, TimeZone: Zone), ct));
        await Call("read game after move", () => client.GetEventAsync(t, id, ct));
        await Call("read join codes after move", () => client.ListJoinCodesAsync(t, id, ct));

        // #1384: a game the sender made in Tracking itself, with no end and no zone, then a send into it (Q23). The send
        // sets the plan's start, end and zone with the same PUT as a moved start, and reads them back with the typed client.
        var owned = await Call("owned game create", () => client.CreateEventAsync(t,
            new CreateTrackingEvent("Contract Owned", "Test field", OwnedStart, 1, 300000000, -970000000, "BARON"), ct));
        await Call("owned game set times", () => client.EditEventAsync(t, owned.Id, new EditTrackingEvent(StartsAt: MovedStart, EndsAt: MovedEnd, TimeZone: Zone), ct));
        await Call("read owned game", () => client.GetEventAsync(t, owned.Id, ct));

        // Reads. G03 = the send check (mine, detail), G05 = game day (roster, codes), G06 = units.
        await Call("read mine (G03)", () => client.GetMineAsync(t, false, ct));
        await Call("read game (G03)", () => client.GetEventAsync(t, id, ct));
        await Call("read roster (G05)", () => client.GetRosterAsync(t, id, ct));
        await Call("read join codes (G05)", () => client.ListJoinCodesAsync(t, id, ct));
        await Call("read units (G06)", () => client.ListUnitsAsync(t, id, ct));
        await Call("read map (G03)", () => client.GetAoConfigAsync(t, id, ct));
        await Call("read points (G03)", () => client.ListPoisAsync(t, id, owner, ct));
        await Call("read zones (G03)", () => client.ListZonesAsync(t, id, ct));

        // #1310. What happens to people after the send. Wire ids come from the roster read above.
        uint Wire(string email) => members.Single(m => m.Email == email).WireId;
        uint p1 = Wire("p1@example.com"), p2 = Wire("p2@example.com");

        await Call("member revoke", () => client.RevokeMemberAsync(t, id, p2, "Left the side", ct));
        await Call("read roster after revoke", () => client.GetRosterAsync(t, id, ct));
        await Call0("member unrevoke", () => client.UnrevokeMemberAsync(t, id, p2, ct));
        // The real server answers 200 when the member is not removed. A fake that says 409 would hide a retry bug.
        await Call0("member unrevoke again", () => client.UnrevokeMemberAsync(t, id, p2, ct));
        await Call("read roster after unrevoke", () => client.GetRosterAsync(t, id, ct));

        // A marshal moves a player in Tracking's own app. Planning has no call for it, so this goes by hand.
        var move = new HttpRequestMessage(HttpMethod.Put, $"events/{id}/members/{p1}/unit") { Content = JsonContent.Create(new { unitWireId = platoon.WireId }) };
        move.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        HttpResponseMessage moved = await http.SendAsync(move, ct);
        moved.EnsureSuccessStatusCode();
        seen.Add(new Seen("field move", typeof(JsonElement), rec.Last!.Value.Route, rec.Last.Value.Status, rec.Last.Value.Body));
        await Call("read roster after field move", () => client.GetRosterAsync(t, id, ct));

        // The role goes in again with Planning's current unit name. Only p2 is sent, so the moved player is left alone.
        await Call("role re-import", () => client.ImportRosterAsync(t, id,
            [new TrackingRosterRow("p2@example.com", "WOLF", "1st Platoon (Blue)/Alpha", "SquadLeader")], ct));
        await Call("read roster after role re-import", () => client.GetRosterAsync(t, id, ct));

        /* #1065. THE UPDATE ITSELF, not hand-written calls. Planning's SendUpdatePlan decides what to write from the roster this
         * server reports, and the steps below write it in the order SendJobExecutor does. WHY: the Send tests prove the plan
         * on the fake only. Here the real server shows that a role change sent after a field move keeps the move, by both
         * routes, and that a removal stays a removal when the next update re-imports the side. */
        Guid platoonId = Guid.NewGuid(), squadId = Guid.NewGuid();
        const string squadLabel = "1st Platoon (Blue)/Alpha";
        SentState State(params SentPlayer[] players) => new(senderEmail, null, null, null,
            [new SentUnit(platoonId, "Platoon", "1st Platoon (Blue)"), new SentUnit(squadId, "Squad", "Alpha")],
            [.. players], [], null, "", null, [], [], []);
        // The baseline: p1 and p2 where the last send put them. p2 has the role the re-import above gave.
        SentPlayer raven = new("p1@example.com", "RAVEN", squadLabel, squadId, "Soldier");
        SentPlayer wolf = new("p2@example.com", "WOLF", squadLabel, squadId, "SquadLeader");
        SentState then = State(raven, wolf);
        bool roleRoute = meta0?.Features.Contains(TrackingFeatures.MembersRole, StringComparer.OrdinalIgnoreCase) == true;

        async Task<UpdateActions> Update(string name, SentState from, SentState to, string[] keys, bool useRoleRoute)
        {
            IReadOnlyList<TrackingMember> now = await TrackingUnitLabels.ReadRosterAsync(client, t, id, ct);
            UpdateActions plan = SendUpdatePlan.Compute(from, to, now, owner, keys, new Dictionary<string, string>(), useRoleRoute);
            foreach (RoleChange rc in plan.Roles)
                await Call0($"{name}: role route", () => client.SetMemberRoleAsync(t, id, rc.Wire, rc.Role, ct));
            if (plan.Rows.Count > 0)
                await Call($"{name}: import", () => client.ImportRosterAsync(t, id, plan.Rows.ToList(), ct));
            foreach (uint wire in plan.Revokes.Select(x => x.Wire))
                await Call($"{name}: revoke", () => client.RevokeMemberAsync(t, id, wire, "Removed by a leader in BLUFOR Planning", ct));
            await Call($"read roster after {name}", () => client.GetRosterAsync(t, id, ct));
            return plan;
        }

        // 1. p1 was moved to the platoon in the field (above). A leader makes p1 a squad leader. This server lists T11.
        SentState now = State(raven with { Role = "SquadLeader" }, wolf);
        UpdateActions done = await Update("update role", then, now, ["role:p1@example.com"], roleRoute);
        then = SendUpdatePlan.Settle(then, now, done.Done);

        // 2. The same, by the re-import an older Tracking without T11 gets. The row carries the unit this server reports.
        now = State(raven with { Role = "PlatoonLeader" }, wolf);
        done = await Update("update role by import", then, now, ["role:p1@example.com"], useRoleRoute: false);
        then = SendUpdatePlan.Settle(then, now, done.Done);

        // 3. A leader takes p2 off the side: a revoke, not a row.
        now = State(raven with { Role = "PlatoonLeader" });
        done = await Update("update removal", then, now, ["remove:p2@example.com"], roleRoute);
        then = SendUpdatePlan.Settle(then, now, done.Done);

        // 4. The next update re-imports the side. p2 is back in the plan with a new callsign and that change is ticked too.
        // p2 is revoked, so the plan sends no row for them: only p1's callsign travels.
        now = State(raven with { Role = "PlatoonLeader", Callsign = "RAVEN-1" }, wolf with { Callsign = "WOLF-2" });
        await Update("update after removal", then, now, ["callsign:p1@example.com", "callsign:p2@example.com"], useRoleRoute: false);
        // #1311: the end call. It cannot be undone, so it runs last.
        await Call0("end game", () => client.EndEventAsync(t, id, ct));
        await Call("read game after end", () => client.GetEventAsync(t, id, ct));
        return seen;
    }

    private sealed class Factory(HttpMessageHandler h) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(h, disposeHandler: false);
    }
}
