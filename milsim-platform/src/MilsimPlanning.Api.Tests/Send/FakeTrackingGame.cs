using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Time.Testing;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>How a fault injected into the fake Tracking behaves.</summary>
public enum Fault
{
    /// <summary>Tracking answers 500 and has applied nothing.</summary>
    Error500,

    /// <summary>The connection drops before Tracking sees the request.</summary>
    DropBefore,

    /// <summary>
    /// Tracking APPLIES the write and then the connection drops, so the answer is lost. This is the
    /// case that makes a retry dangerous: the thing is there and the sender does not know it.
    /// </summary>
    DropAfter,

    /// <summary>Tracking knows the token and refuses the person: not in the game, or too low a role (#1292). The 401 of a dead token is <see cref="FakeTrackingGame.RevokedBearers"/>.</summary>
    Error403,

    /// <summary>
    /// Tracking APPLIES the write, but answers only after the client gave up waiting: a slow, loaded
    /// Tracking (#1282). Unlike <see cref="DropAfter"/> this goes through the client's real timeout.
    /// </summary>
    Late,
}

/// <summary>
/// A Tracking game API with state (#1051), standing in for a Tracking test instance. It keeps games, units,
/// members, points, zones, orders and the AO, and answers the routes the send job uses with the rules the
/// real ones have (airsoft-app 10db35a): a game's owner is its first member; units are made from a roster
/// row's "a/b" label and reused by (kind, parent, name) ignoring case; the roster is an upsert by email and
/// one label over 32 characters fails the whole import with a 500; a point is listed only to a member of
/// its audience; a zone has no audience; an order with a client id is made once.
///
/// <para>NOTHING HERE TOUCHES A NETWORK. It is the HTTP handler under the real client, so the client's own
/// requests and parsing run, and no test can reach a real Tracking.</para>
///
/// <para><b>FAULTS</b> (<see cref="Inject"/>) make a route fail on its Nth call, so a test can stop a send
/// at any write and then retry. <see cref="Counts"/> says how many of each thing exist, so "nothing was
/// added twice" is a number.</para>
/// </summary>
public sealed class FakeTrackingGame
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly Dictionary<string, (int AfterCalls, Fault Kind, int Times)> _faults = [];
    private readonly Dictionary<string, int> _calls = [];

    private sealed class Member { public int Wire; public string Email = ""; public string Callsign = ""; public string? Unit; public int? UnitWire; public int Role; public bool Revoked; public bool SignedUp; public bool CheckedIn; public DateTimeOffset? GateScannedAt; }
    private sealed class Unit { public int Wire; public string Name = ""; public string Kind = ""; public int? Parent; }
    private sealed class Poi { public int Wire; public JsonElement Body; public string Scope = ""; public int? UnitWire; }
    private sealed class Game
    {
        public Guid Id = Guid.NewGuid(); public int Wire; public string Name = ""; public string? Location; public DateTimeOffset StartsAt; public string State = "Scheduled";
        public string OwnerEmail = ""; public List<Member> Members = []; public List<Unit> Units = []; public List<Poi> Pois = []; public List<JsonElement> Zones = [];
        public Dictionary<string, JsonElement> Orders = []; public List<(Guid Id, string Kind, int MaxUses, DateTimeOffset ExpiresAt)> Codes = []; public Dictionary<Guid, int> CodeUses = []; public JsonElement? Boundary; public JsonElement Grid = Default.Grid; public JsonElement? Basemap;
        public Dictionary<string, string> Planning = [];
        public DateTimeOffset? EndsAt; public string? TimeZone;
    }
    private static class Default
    {
        public static readonly JsonElement Grid = JsonDocument.Parse("""{"mode":"None","cellMeters":0,"originLatE7":null,"originLonE7":null,"labelPlacement":"Cell","labelSize":"Medium","lineWidthPx":2,"lineOpacityPct":55,"lineColor":"white"}""").RootElement.Clone();
    }

    private readonly List<Game> _games = [];

    /// <summary>The address the token's owner has in Tracking. One sender in these tests.</summary>
    public string OwnerEmail { get; set; } = "sender@example.com";

    /// <summary>
    /// The fake's "now" (#1392). Never the real clock: the fixture dates are fixed, so a real "now" makes a test pass or fail
    /// by the calendar day it runs on. <see cref="FakeTrackingApiServer"/> sets the host's test clock here, so the fake and
    /// Planning share one "now". On its own the fake starts at the same instant as <c>PlanningApiFactory.Clock</c>.
    /// </summary>
    public TimeProvider Clock { get; set; } = new FakeTimeProvider(FakeTrackingApiServer.TestEpoch);

    public static readonly string[] Roles = ["Soldier", "SquadLeader", "PlatoonLeader", "FactionLeader", "Marshal"];

    /// <summary>Makes the <paramref name="afterCalls"/>+1-th call to <paramref name="route"/> ("POST pois") fail this way, <paramref name="times"/> times.</summary>
    public void Inject(string route, int afterCalls, Fault kind, int times = 1)
    {
        lock (_gate) { _faults[route] = (afterCalls, kind, times); _calls[route] = 0; }
    }

    public void ClearFaults() { lock (_gate) { _faults.Clear(); } }

    /// <summary>What exists, for "nothing was added twice".</summary>
    public (int Games, int Units, int Members, int Pois, int Zones, int Orders) Counts(Guid? eventId = null)
    {
        lock (_gate)
        {
            IEnumerable<Game> g = eventId is null ? _games : _games.Where(x => x.Id == eventId);
            return (g.Count(), g.Sum(x => x.Units.Count), g.Sum(x => x.Members.Count), g.Sum(x => x.Pois.Count), g.Sum(x => x.Zones.Count), g.Sum(x => x.Orders.Count));
        }
    }

    public IReadOnlyList<Guid> GameIds() { lock (_gate) return _games.Select(g => g.Id).ToList(); }

    /// <summary>Everything a member of this side can read about a game: its points' names, for a leak check.</summary>
    public IReadOnlyList<string> PointNames(Guid eventId) { lock (_gate) return Find(eventId).Pois.Select(p => p.Body.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? "" : "").ToList(); }
    public IReadOnlyList<string> ZoneLabels(Guid eventId) { lock (_gate) return Find(eventId).Zones.Select(z => z.TryGetProperty("label", out JsonElement n) ? n.GetString() ?? "" : "").ToList(); }
    /// <summary>The callsign Tracking holds for an email, to check a send did not overwrite it.</summary>
    public string? CallsignOf(Guid eventId, string email) { lock (_gate) return Find(eventId).Members.Single(m => m.Email == email).Callsign; }

    public IReadOnlyList<(string Email, string Role, string? Unit)> Roster(Guid eventId) { lock (_gate) return Find(eventId).Members.Select(m => (m.Email, Roles[m.Role], m.Unit)).ToList(); }
    public DateTimeOffset StartOf(Guid eventId) { lock (_gate) return Find(eventId).StartsAt; }
    public string? BoundaryOf(Guid eventId) { lock (_gate) return Find(eventId).Boundary?.GetRawText(); }
    public IReadOnlyList<string> UnitNames(Guid eventId) { lock (_gate) return Find(eventId).Units.Select(u => $"{u.Kind}:{u.Name}").ToList(); }

    /// <summary>A game that already exists, owned by the sender, as if they had made it earlier in Tracking itself.</summary>
    public Guid AddOwnedGame(string name, DateTimeOffset startsAt)
    {
        lock (_gate)
        {
            var g = NewGame(name, null, startsAt, OwnerEmail, "BARON");
            return g.Id;
        }
    }

    /// <summary>#1056: players who signed in or checked in, as Tracking reports them. Before check-in Tracking reports nobody.</summary>
    public void MarkPlayers(Guid eventId, bool signedUp, bool checkedIn, params string[] emails)
    {
        lock (_gate)
            foreach (Member m in Find(eventId).Members.Where(m => emails.Contains(m.Email, StringComparer.OrdinalIgnoreCase))) { m.SignedUp = signedUp; m.CheckedIn = checkedIn; }
    }

    /// <summary>T4 (airsoft-app #60): a marshal marks these players at the gate. The mark is apart from <c>checkedIn</c> (a path B player has no phone).</summary>
    public void MarkGate(Guid eventId, DateTimeOffset at, params string[] emails)
    {
        lock (_gate)
            foreach (Member m in Find(eventId).Members.Where(m => emails.Contains(m.Email, StringComparer.OrdinalIgnoreCase))) m.GateScannedAt = at;
    }

    /// <summary>True: the fake answers as a Tracking from before <c>members.gateScan</c>, with no <c>gateScannedAt</c> key on any member.</summary>
    public bool OldTracking { get; set; }

    /// <summary>#1207: a person who is no longer in the game's roster, as when Tracking's owner removed them.</summary>
    public void RemovePlayer(Guid eventId, string email)
    {
        lock (_gate)
            if (Find(eventId).Members.RemoveAll(m => string.Equals(m.Email, email, StringComparison.OrdinalIgnoreCase)) == 0)
                throw new InvalidOperationException("nobody to remove: " + email);
    }

    /// <summary>#1056: the game's state word as Tracking has it ("Scheduled", "Active", "Paused", "Ended").</summary>
    public void SetState(Guid eventId, string state) { lock (_gate) Find(eventId).State = state; }

    /// <summary>#1068: the state word as Tracking has it now, so a test can ask whether a game really ended.</summary>
    public string StateOf(Guid eventId) { lock (_gate) return Find(eventId).State; }

    /// <summary>#1056: people who have joined with the game's walk-up code.</summary>
    public void UseWalkUpCode(Guid eventId, int uses) { lock (_gate) { Game g = Find(eventId); g.CodeUses[g.Codes[0].Id] = uses; } }

    /// <summary>Someone already in a game before Planning sends, at the role Tracking has them (<see cref="Roles"/>).</summary>
    public void AddMember(Guid eventId, string email, string callsign, string role, string? unit = null)
    {
        lock (_gate)
        {
            Game g = Find(eventId);
            g.Members.Add(new Member { Wire = g.Members.Max(x => x.Wire) + 1, Email = email, Callsign = callsign, Unit = unit, Role = Array.IndexOf(Roles, role) });
        }
    }

    /// <summary>
    /// A marshal moves a player in Tracking's own app, after the send. Like the real route (<c>PUT /events/{id}/members/{w}/unit</c>,
    /// airsoft-app CommandEndpoints.cs:128-140) it sets ONLY the unit id. The <c>unit</c> text stays as the last import wrote it (#1287).
    /// </summary>
    public void MoveMember(Guid eventId, string email, string unitLabel)
    {
        lock (_gate)
        {
            Game g = Find(eventId);
            Member m = g.Members.Single(x => string.Equals(x.Email, email, StringComparison.OrdinalIgnoreCase));
            m.UnitWire = UnitWireOf(g, unitLabel);
        }
    }

    /// <summary>The OLD fake move: the text and the id change together. No real Tracking does this; it is the control for #1287.</summary>
    public void MoveMemberTextAndId(Guid eventId, string email, string unitLabel)
    {
        lock (_gate)
        {
            Game g = Find(eventId);
            Member m = g.Members.Single(x => string.Equals(x.Email, email, StringComparison.OrdinalIgnoreCase));
            m.Unit = unitLabel; m.UnitWire = UnitWireOf(g, unitLabel);
        }
    }

    private int UnitWireOf(Game g, string unitLabel)
    {
        string[] parts = unitLabel.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Unit platoon = UnitFor(g, parts[0], "Platoon", null);
        return parts.Length == 1 ? platoon.Wire : UnitFor(g, parts[1], "Squad", platoon.Wire).Wire;
    }

    /// <summary>A marshal removes a player in Tracking's own app.</summary>
    public void RevokeMember(Guid eventId, string email)
    {
        lock (_gate) Find(eventId).Members.Single(x => string.Equals(x.Email, email, StringComparison.OrdinalIgnoreCase)).Revoked = true;
    }

    /// <summary>One member as Tracking has them now.</summary>
    public (string Callsign, string? Unit, string Role, bool Revoked)? MemberOf(Guid eventId, string email)
    {
        lock (_gate)
        {
            Member? m = Find(eventId).Members.FirstOrDefault(x => string.Equals(x.Email, email, StringComparison.OrdinalIgnoreCase));
            // The unit a player is in NOW is the one the id names. The text may be stale after a field move (#1287).
            return m is null ? null : (m.Callsign, LabelOfWire(Find(eventId), m.UnitWire) ?? m.Unit, Roles[m.Role], m.Revoked);
        }
    }

    /// <summary>The stale <c>unit</c> text of a member, as a roster read returns it next to <c>unitWireId</c>.</summary>
    public string? UnitTextOf(Guid eventId, string email)
    {
        lock (_gate) return Find(eventId).Members.Single(x => string.Equals(x.Email, email, StringComparison.OrdinalIgnoreCase)).Unit;
    }

    private static string? LabelOfWire(Game g, int? wire)
    {
        Unit? u = g.Units.FirstOrDefault(x => x.Wire == wire);
        if (u is null) return null;
        Unit? parent = u.Parent is { } pw ? g.Units.FirstOrDefault(x => x.Wire == pw) : null;
        return parent is null ? u.Name : $"{parent.Name}/{u.Name}";
    }

    /// <summary>Calls the fake has seen, so a test can say what was NOT sent.</summary>
    public int ImportCalls { get; private set; }

    /// <summary>The owner's row, under another address than the one Planning knows: Tracking's account email need not match.</summary>
    public void ChangeOwnerRowEmail(Guid eventId, string email) { lock (_gate) Find(eventId).Members[0].Email = email; }

    private Game Find(Guid id) => _games.Single(g => g.Id == id);

    private Game NewGame(string name, string? location, DateTimeOffset startsAt, string ownerEmail, string callsign)
    {
        var g = new Game { Wire = _games.Count == 0 ? 1 : _games.Max(x => x.Wire) + 1, Name = name, Location = location, StartsAt = startsAt, OwnerEmail = ownerEmail };
        g.Members.Add(new Member { Wire = 1, Email = ownerEmail, Callsign = callsign, Role = 3 });
        _games.Add(g);
        return g;
    }

    public bool Handles(string path) =>
        path.StartsWith("/events", StringComparison.Ordinal);

    /// <summary>Tokens Tracking has revoked: a call with one answers 401.</summary>
    public HashSet<string> RevokedBearers { get; } = [];

    /// <summary>The caller is in none of the games (a co-leader added after the send, #1292): "mine" answers an empty list.</summary>
    public bool MineEmpty { get; set; }

    /// <summary>
    /// How long every call waits before Tracking reads it, as on a loaded machine (#1282). The flake in #1282
    /// showed only when the send ran slowly, so a test can make it slow on purpose and on every run.
    /// </summary>
    public TimeSpan Latency { get; set; }

    /// <summary>
    /// The handler's way in: waits <see cref="Latency"/>, answers, and for a <see cref="Fault.Late"/> holds the
    /// answer until the client's timeout cancels <paramref name="ct"/>. The cap only stops a test that set no timeout from hanging.
    /// </summary>
    public async Task<HttpResponseMessage> HandleAsync(string method, string path, string body, string? bearer, CancellationToken ct)
    {
        if (Latency > TimeSpan.Zero) await Task.Delay(Latency, ct);
        HttpResponseMessage answer = Handle(method, path, body, bearer, out bool late);
        if (late)
        {
            await Task.Delay(TimeSpan.FromSeconds(60), ct);
            throw new InvalidOperationException("Fault.Late needs a client timeout under 60 s; the client waited for the answer.");
        }
        return answer;
    }

    public HttpResponseMessage Handle(string method, string path, string body, string? bearer = null) => Handle(method, path, body, bearer, out _);

    private HttpResponseMessage Handle(string method, string path, string body, string? bearer, out bool late)
    {
        late = false;
        if (bearer is not null && RevokedBearers.Contains(bearer)) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        string route = RouteKey(method, path);
        lock (_gate)
        {
            Fault? fault = null;
            if (_faults.TryGetValue(route, out var f))
            {
                int n = _calls[route]++;
                if (n >= f.AfterCalls && f.Times > 0) { fault = f.Kind; _faults[route] = (f.AfterCalls, f.Kind, f.Times - 1); }
            }
            if (fault == Fault.DropBefore) throw new HttpRequestException("Connection dropped before Tracking saw it");
            if (fault == Fault.Error500) return Json(500, new { error = "boom" });
            if (fault == Fault.Error403) return Json(403, new { error = "forbidden" });
            HttpResponseMessage answer = Route(method, path, body);
            if (fault == Fault.DropAfter) throw new HttpRequestException("Connection dropped after Tracking applied it");
            late = fault == Fault.Late;
            return answer;
        }
    }

    private static string RouteKey(string method, string path)
    {
        string p = path.Split('?')[0];
        p = Regex.Replace(p, @"^/events/[0-9a-f-]{36}", "/events/{id}");
        p = Regex.Replace(p, @"/(members|orders)/\d+", "/$1/{w}");
        return $"{method} {p.TrimStart('/')}".Replace("events/{id}/", "");
    }

    private HttpResponseMessage Route(string method, string path, string body)
    {
        string p = path.Split('?')[0];
        if (method == "POST" && p == "/events") return CreateEvent(body);
        if (method == "GET" && p == "/events/mine") return Json(200, _games.Where(g => !MineEmpty && g.OwnerEmail == OwnerEmail).Select(Mine));

        Match m = Regex.Match(p, @"^/events/(?<id>[0-9a-f-]{36})(?<rest>/.*)?$");
        if (!m.Success) return new HttpResponseMessage(HttpStatusCode.NotFound);
        Game? g = _games.FirstOrDefault(x => x.Id == Guid.Parse(m.Groups["id"].Value));
        if (g is null) return new HttpResponseMessage(HttpStatusCode.NotFound);
        string rest = m.Groups["rest"].Value;

        Match ru = Regex.Match(rest, @"^/units/(?<w>\d+)$");
        if (method == "PUT" && ru.Success) return RenameUnit(g, int.Parse(ru.Groups["w"].Value), body);

        Match rv = Regex.Match(rest, @"^/members/(?<w>\d+)/revoke$");
        if (method == "POST" && rv.Success) return Revoke(g, int.Parse(rv.Groups["w"].Value), body);

        Match ur = Regex.Match(rest, @"^/members/(?<w>\d+)/unrevoke$");
        if (method == "POST" && ur.Success) return Unrevoke(g, int.Parse(ur.Groups["w"].Value));

        Match au = Regex.Match(rest, @"^/members/(?<w>\d+)/unit$");
        if (method == "PUT" && au.Success) return AssignUnit(g, int.Parse(au.Groups["w"].Value), body);

        Match rr = Regex.Match(rest, @"^/members/(?<w>\d+)/role$");
        if (method == "PUT" && rr.Success) return SetRole(g, int.Parse(rr.Groups["w"].Value), body);

        return (method, rest) switch
        {
            ("GET", "") => Json(200, Detail(g)),
            ("PUT", "") => EditEvent(g, body),
            ("PUT", "/briefing") => PutBriefing(g, body),
            ("GET", "/briefing") => GetBriefing(),
            ("POST", "/briefing/files") => PostBriefingFile(body),
            ("POST", "/units") => AddUnit(g, body),
            ("GET", "/units") => Json(200, g.Units.Select(UnitJson)),
            ("POST", "/roster") => Import(g, body),
            ("GET", "/roster") => Json(200, g.Members.Select(m => MemberJson(g, m))),
            ("PUT", "/boundary") => SetBoundary(g, body),
            ("PUT", "/grid") => SetGrid(g, body),
            ("PUT", "/basemap") => SetBasemap(g, body),
            ("GET", "/ao-config") => Json(200, Ao(g)),
            ("POST", "/pois") => AddPoi(g, body),
            ("GET", "/pois") => ListPois(g, path),
            ("POST", "/zones") => AddZone(g, body),
            ("GET", "/zones") => Json(200, new { zones = g.Zones }),
            ("POST", "/orders") => AddOrder(g, body),
            ("POST", "/end") => End(g),
            ("POST", "/join-codes") => AddJoinCode(g, body),
            ("GET", "/join-codes") => Json(200, g.Codes.Select(c => new
            {
                id = c.Id, hint = "…" + c.Id.ToString("N")[..4], role = "Soldier", unitId = (Guid?)null, expiresAt = c.ExpiresAt, maxUses = c.MaxUses,
                uses = g.CodeUses.GetValueOrDefault(c.Id), usesRemaining = c.MaxUses - g.CodeUses.GetValueOrDefault(c.Id), revokedAt = (DateTimeOffset?)null, usable = true, kind = c.Kind,
            })),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
    }

    private HttpResponseMessage CreateEvent(string body)
    {
        using JsonDocument d = JsonDocument.Parse(body);
        JsonElement r = d.RootElement;
        string name = (r.GetProperty("name").GetString() ?? "").Trim();
        if (name.Length == 0) return Json(400, new { error = "Give the game a name.", reason = "nameBlank" });
        if (name.Length > 120) return Json(400, new { error = "A game name can be at most 120 characters.", reason = "nameTooLong" });
        string? callsign = r.TryGetProperty("callsign", out JsonElement c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
        Game g = NewGame(name, r.TryGetProperty("location", out JsonElement l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null,
            r.GetProperty("startsAt").GetDateTimeOffset(), OwnerEmail, callsign ?? "Player-1A2B");
        if (!TakePlanning(g, r, out HttpResponseMessage? refused)) return refused!;
        TakeEnd(g, r);
        return Json(201, new
        {
            id = g.Id, wireId = g.Wire, name = g.Name, location = g.Location, startsAt = g.StartsAt, state = g.State,
            session = new { index = 0, count = 1, clockRunning = false }, memberCount = 0, myWireId = 1, myCallsign = g.Members[0].Callsign, center = (object?)null,
        });
    }

    private object Mine(Game g) => new
    {
        id = g.Id, wireId = g.Wire, name = g.Name, location = g.Location, startsAt = g.StartsAt, state = g.State,
        session = new { index = 0, count = 1, clockRunning = false }, myWireId = 1, role = "FactionLeader", revoked = false, revokedAt = (DateTimeOffset?)null,
        myCallsign = g.Members[0].Callsign, memberCount = g.Members.Count, onMapCount = 0, phoneSetUp = false, center = (object?)null,
        hasBoundary = g.Boundary is not null, leaderCallsign = g.Members[0].Callsign, ownerIsMe = true,
    };

    private object Detail(Game g) => new
    {
        id = g.Id, wireId = g.Wire, name = g.Name, location = g.Location, startsAt = g.StartsAt, state = g.State,
        session = new { index = 0, count = 1, clockRunning = false }, members = g.Members.Select(m => MemberJson(g, m)), boundary = g.Boundary, grid = g.Grid, basemap = g.Basemap,
        // T2 and T3 on the detail, as Tracking returns them (airsoft-app Program.cs:838-839): null when never sent,
        // so the G09 rows 2 and 18 can read them back through this GET and not through the fake's own state.
        endsAt = g.EndsAt, timeZone = g.TimeZone,
        planningEventId = g.Planning.GetValueOrDefault("planningEventId"), planningUrl = g.Planning.GetValueOrDefault("planningUrl"),
        planningSide = g.Planning.GetValueOrDefault("planningSide"), planningEventName = g.Planning.GetValueOrDefault("planningEventName"),
    };

    /// <summary>
    /// The roster text is built from the unit record, as Tracking does since #1287: a field move or a rename changes the label.
    /// A member with no unit record keeps the stored text. (<see cref="UnitTextOf"/> still reads the stale text, for the #1287 control.)
    /// </summary>
    private object MemberJson(Game g, Member m)
    {
        var json = new Dictionary<string, object?>
        {
            ["wireId"] = m.Wire, ["email"] = m.Email, ["emailHidden"] = false, ["callsign"] = m.Callsign, ["unit"] = LabelOfWire(g, m.UnitWire) ?? m.Unit, ["kind"] = "Player",
            ["unitWireId"] = m.UnitWire, ["role"] = Roles[m.Role], ["platoonColor"] = null, ["keyed"] = false, ["revoked"] = m.Revoked, ["canSign"] = false,
            ["signedUp"] = m.SignedUp, ["checkedIn"] = m.CheckedIn, ["keyIssuedAt"] = null, ["invitedAt"] = null,
        };
        // T4 (airsoft-app #60): a Tracking with the feature sends the field on every member, null when not marked.
        // An older Tracking has no such key at all, so a test can set <see cref="OldTracking"/> to prove Planning copes.
        if (!OldTracking) json["gateScannedAt"] = m.GateScannedAt;
        return json;
    }

    private static object UnitJson(Unit u) => new { wireId = u.Wire, name = u.Name, kind = u.Kind, parentUnitWireId = u.Parent };

    /// <summary>PUT /events/{id}: the start moves, and the live walk-up codes move with it (EventLifecycleEndpoints.cs:61-72).</summary>
    private HttpResponseMessage EditEvent(Game g, string body)
    {
        using JsonDocument d = JsonDocument.Parse(body);
        if (!TakePlanning(g, d.RootElement, out HttpResponseMessage? refused)) return refused!;
        TakeEnd(g, d.RootElement);
        if (d.RootElement.TryGetProperty("startsAt", out JsonElement s) && s.ValueKind == JsonValueKind.String && s.GetDateTimeOffset() != g.StartsAt)
        {
            g.StartsAt = s.GetDateTimeOffset();
            // The real rule (EventLifecycleEndpoints.cs:61-72, JoinCodes.cs InviteExpiry): a live INVITE code runs to a day after the
            // new start, but never less than an hour from now. Gate codes keep their own clock. Found by the contract test (#1311).
            DateTimeOffset now = Clock.GetUtcNow(), byGame = g.StartsAt.AddHours(24), floor = now.AddHours(1);
            for (int i = 0; i < g.Codes.Count; i++)
                if (string.Equals(g.Codes[i].Kind, "invite", StringComparison.OrdinalIgnoreCase) && g.Codes[i].ExpiresAt > now)
                    g.Codes[i] = (g.Codes[i].Id, g.Codes[i].Kind, g.Codes[i].MaxUses, byGame > floor ? byGame : floor);
        }
        EditCalls++;
        return Json(200, Summary(g));
    }

    /// <summary>Shapes.Summarize on the real server: the answer to PUT /events/{id} and to the state routes (start, end, ...).</summary>
    private static object Summary(Game g) => new
    {
        id = g.Id, wireId = g.Wire, name = g.Name, location = g.Location, startsAt = g.StartsAt, state = g.State,
        session = new { index = 0, count = 1, clockRunning = false }, memberCount = g.Members.Count,
    };

    public int EditCalls { get; private set; }

    /// <summary>T3: the four planning fields, with Tracking's one rule: a URL must start with the Planning prefix.</summary>
    private bool TakePlanning(Game g, JsonElement r, out HttpResponseMessage? refused)
    {
        refused = null;
        foreach (string f in new[] { "planningEventId", "planningUrl", "planningSide", "planningEventName" })
            if (r.TryGetProperty(f, out JsonElement v) && v.ValueKind != JsonValueKind.Null) g.Planning[f] = v.ToString();
        if (g.Planning.TryGetValue("planningUrl", out string? u) && !u.StartsWith("https://blufor.hexception.com/plan/", StringComparison.Ordinal))
        { g.Planning.Remove("planningUrl"); refused = Json(400, new { error = "Bad plan link.", reason = "planningUrl" }); return false; }
        return true;
    }

    /// <summary>T2: the end and zone, absent = unchanged, as in Tracking's POST and PUT.</summary>
    private static void TakeEnd(Game g, JsonElement r)
    {
        if (r.TryGetProperty("endsAt", out JsonElement e) && e.ValueKind == JsonValueKind.String) g.EndsAt = e.GetDateTimeOffset();
        if (r.TryGetProperty("timeZone", out JsonElement z) && z.ValueKind == JsonValueKind.String) g.TimeZone = z.GetString();
    }

    /// <summary>What the game holds of the Planning link (T3); empty when none was sent.</summary>
    public IReadOnlyDictionary<string, string> PlanningOf(Guid id) { lock (_gate) return new Dictionary<string, string>(_games.Single(g => g.Id == id).Planning); }

    /// <summary>T5: rename one unit. Two siblings may not share a name, as in Tracking's create.</summary>
    private HttpResponseMessage RenameUnit(Game g, int wire, string body)
    {
        Unit? u = g.Units.FirstOrDefault(x => x.Wire == wire);
        if (u is null) return new HttpResponseMessage(HttpStatusCode.NotFound);
        using JsonDocument d = JsonDocument.Parse(body);
        string name = (d.RootElement.GetProperty("name").GetString() ?? "").Trim();
        if (g.Units.Any(x => x != u && x.Kind == u.Kind && x.Parent == u.Parent && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)))
            return Json(409, new { error = "A unit with that name exists.", reason = "unitNameTaken" });
        u.Name = name;
        // The members keep the label they were imported with, as they do in Tracking until its next import.
        return Json(200, UnitJson(u));
    }

    /// <summary>The bodies of every Event briefing version put, so a test can read what was sent.</summary>
    public List<string> Briefings { get; } = [];

    /// <summary>The file names of every briefing file posted (read from the multipart header), in order.</summary>
    public List<string> BriefingFiles { get; } = [];

    private readonly Dictionary<Guid, string> _briefingFileNames = [];
    private object? _briefing;

    private HttpResponseMessage PostBriefingFile(string body)
    {
        Match m = Regex.Match(body, "filename=\"?(?<n>[^\";\\r\\n]+)");
        string name = m.Success ? m.Groups["n"].Value : "?";
        BriefingFiles.Add(name);
        Guid id = new(BriefingFiles.Count, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1);
        _briefingFileNames[id] = name;
        // 200, as Tracking answers (Briefing.cs: Results.Ok).
        return Json(200, new { id, name, contentType = "application/pdf", sizeBytes = 4, sha256 = "abc123" });
    }

    /// <summary>
    /// Tracking's PUT reads <c>sections</c> and <c>files</c> (a list of { id, audience }) and ignores any other name.
    /// The fake reads the same two names, so a client that sends the files under another name gets a version with no
    /// files here too, as it does in Tracking. An id that was never uploaded is refused, as Tracking refuses it.
    /// </summary>
    private HttpResponseMessage PutBriefing(Game g, string body)
    {
        using JsonDocument d = JsonDocument.Parse(body);
        var files = new List<object>();
        if (d.RootElement.TryGetProperty("files", out JsonElement fl) && fl.ValueKind == JsonValueKind.Array)
            foreach (JsonElement f in fl.EnumerateArray())
            {
                Guid id = f.GetProperty("id").GetGuid();
                if (!_briefingFileNames.TryGetValue(id, out string? name))
                    return Json(400, new { error = "A file in the list is not one of this game's uploads.", reason = "fileUnknown" });
                string audience = f.TryGetProperty("audience", out JsonElement a) && a.ValueKind == JsonValueKind.String ? a.GetString()! : "all";
                files.Add(new { id, name, contentType = "application/pdf", sizeBytes = 4, sha256 = "abc123", audience });
            }
        var sections = new List<object>();
        if (d.RootElement.TryGetProperty("sections", out JsonElement sl) && sl.ValueKind == JsonValueKind.Array)
            foreach ((JsonElement x, int i) in sl.EnumerateArray().Select((x, i) => (x, i)))
                sections.Add(new { order = i, title = x.GetProperty("title").GetString(), bodyMarkdown = x.GetProperty("bodyMarkdown").GetString(), audience = x.GetProperty("audience").GetString() });
        Briefings.Add(body);
        _briefing = new { version = Briefings.Count, publishedAt = DateTimeOffset.UnixEpoch, sections, files };
        return Json(200, new { version = Briefings.Count, publishedAt = DateTimeOffset.UnixEpoch });
    }

    /// <summary>GET /events/{id}/briefing as the owner sees it: every section and file of the last version.</summary>
    private HttpResponseMessage GetBriefing() =>
        Json(200, _briefing ?? new { version = 0, publishedAt = (DateTimeOffset?)null, sections = Array.Empty<object>(), files = Array.Empty<object>() });

    private HttpResponseMessage AddUnit(Game g, string body)
    {
        using JsonDocument d = JsonDocument.Parse(body);
        string name = (d.RootElement.GetProperty("name").GetString() ?? "").Trim();
        string kind = d.RootElement.GetProperty("kind").GetString()!;
        int? parent = d.RootElement.TryGetProperty("parentUnitWireId", out JsonElement pe) && pe.ValueKind == JsonValueKind.Number ? pe.GetInt32() : null;
        if (name.Length > 64) return Json(500, new { error = "database" });
        var u = new Unit { Wire = g.Units.Count == 0 ? 1 : g.Units.Max(x => x.Wire) + 1, Name = name, Kind = char.ToUpper(kind[0]) + kind[1..].ToLowerInvariant(), Parent = parent };
        g.Units.Add(u);   // no idempotency key: a second call makes a second unit, as in Tracking
        return Json(201, UnitJson(u));
    }

    private Unit UnitFor(Game g, string name, string kind, int? parent)
    {
        Unit? found = g.Units.FirstOrDefault(u => u.Kind == kind && u.Parent == parent && string.Equals(u.Name, name, StringComparison.OrdinalIgnoreCase));
        if (found is not null) return found;
        var u = new Unit { Wire = g.Units.Count == 0 ? 1 : g.Units.Max(x => x.Wire) + 1, Name = name, Kind = kind, Parent = parent };
        g.Units.Add(u);
        return u;
    }

    private HttpResponseMessage Import(Game g, string body)
    {
        ImportCalls++;
        using JsonDocument d = JsonDocument.Parse(body);
        JsonElement[] rows = d.RootElement.GetProperty("rows").EnumerateArray().ToArray();
        // ONE unit label over 32 characters fails the whole import, nothing applied (FieldCoordDb.cs:100).
        if (rows.Any(r => r.TryGetProperty("unit", out JsonElement u) && u.ValueKind == JsonValueKind.String && u.GetString()!.Length > 32))
            return Json(500, new { error = "22001" });

        var errors = new List<object>();
        int added = 0, updated = 0, unitsBefore = g.Units.Count;
        foreach (JsonElement row in rows)
        {
            string email = row.GetProperty("email").GetString() ?? "";
            string callsign = (row.GetProperty("callsign").GetString() ?? "").Trim();
            string? unit = row.TryGetProperty("unit", out JsonElement ue) && ue.ValueKind == JsonValueKind.String ? ue.GetString() : null;
            int role = Array.FindIndex(Roles, x => string.Equals(x, row.GetProperty("role").GetString(), StringComparison.OrdinalIgnoreCase));
            if (!email.Contains('@')) { errors.Add(new { email, callsign, issue = "invalid email" }); continue; }
            if (callsign.Length == 0) { errors.Add(new { email, callsign, issue = "missing callsign" }); continue; }
            if (callsign.Length > 32) { errors.Add(new { email, callsign, issue = "callsign longer than 32 characters" }); continue; }
            if (callsign.Contains('@')) { errors.Add(new { email, callsign, issue = "callsign cannot contain '@'" }); continue; }
            if (role < 0) { errors.Add(new { email, callsign, issue = "unknown role" }); continue; }

            int? unitWire = null;
            if (!string.IsNullOrWhiteSpace(unit))
            {
                string[] parts = unit.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                Unit platoon = UnitFor(g, parts[0], "Platoon", null);
                unitWire = parts.Length == 1 ? platoon.Wire : UnitFor(g, parts[1], "Squad", platoon.Wire).Wire;
            }
            Member? existing = g.Members.FirstOrDefault(x => string.Equals(x.Email, email, StringComparison.OrdinalIgnoreCase));
            if (existing is null) { g.Members.Add(new Member { Wire = g.Members.Max(x => x.Wire) + 1, Email = email.Trim(), Callsign = callsign, Unit = unit, UnitWire = unitWire, Role = role }); added++; }
            else
            {
                existing.Callsign = callsign; existing.Unit = unit; existing.UnitWire = unitWire;
                // The worst case on purpose: an import of a revoked member brings them back, so a test fails if Planning ever sends one.
                existing.Revoked = false;
                // You cannot raise your own role by importing yourself (Program.cs:496); lowering works, which is why the job never sends the owner's row.
                if (string.Equals(existing.Email, OwnerEmail, StringComparison.OrdinalIgnoreCase) && role > existing.Role)
                    errors.Add(new { email, callsign, issue = "you cannot raise your own role" });
                else existing.Role = role;
                updated++;
            }
        }
        return Json(200, new { added, updated, errors, total = g.Members.Count, unitsCreated = g.Units.Count - unitsBefore });
    }

    /// <summary>T11: changes the role and nothing else. A revoked member is a 409, as for revoke, and the owner's role is never lowered.</summary>
    private HttpResponseMessage SetRole(Game g, int wire, string body)
    {
        Member? m = g.Members.FirstOrDefault(x => x.Wire == wire);
        if (m is null) return new HttpResponseMessage(HttpStatusCode.NotFound);
        if (m.Revoked) return Json(409, new { error = "Removed." });
        string? role = JsonDocument.Parse(body).RootElement.TryGetProperty("role", out JsonElement r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
        int at = role is null ? -1 : Array.IndexOf(Roles, role);
        if (at < 0) return Json(400, new { error = "Unknown role." });
        if (m.Wire == 1) return Json(400, new { error = "You cannot change the owner's role." });
        m.Role = at;
        return Json(200, MemberJson(g, m));
    }

    private HttpResponseMessage Revoke(Game g, int wire, string body)
    {
        Member? m = g.Members.FirstOrDefault(x => x.Wire == wire);
        if (m is null) return new HttpResponseMessage(HttpStatusCode.NotFound);
        if (m.Revoked) return Json(409, new { error = "Already removed." });
        if (m.Wire == 1) return Json(400, new { error = "You cannot remove the owner." });
        m.Revoked = true;
        string? reason = JsonDocument.Parse(body).RootElement.TryGetProperty("reason", out JsonElement r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
        return Json(200, new { wireId = m.Wire, revokedAt = Clock.GetUtcNow(), reason });
    }

    /// <summary>
    /// Tracking's unrevoke (EventLifecycleEndpoints.cs): clears the removal and answers <c>{wireId, revoked:false}</c>.
    /// A member who is not removed is NOT an error: the real route answers 200 with the same body.
    /// </summary>
    private HttpResponseMessage Unrevoke(Game g, int wire)
    {
        Member? m = g.Members.FirstOrDefault(x => x.Wire == wire);
        if (m is null) return new HttpResponseMessage(HttpStatusCode.NotFound);
        m.Revoked = false;
        return Json(200, new { wireId = m.Wire, revoked = false });
    }

    /// <summary>A marshal's field move over HTTP (PUT members/{w}/unit): sets the unit id, or clears it with null. 400 for a unit the game does not have.</summary>
    private HttpResponseMessage AssignUnit(Game g, int wire, string body)
    {
        Member? m = g.Members.FirstOrDefault(x => x.Wire == wire);
        if (m is null) return new HttpResponseMessage(HttpStatusCode.NotFound);
        JsonElement u = JsonDocument.Parse(body).RootElement.TryGetProperty("unitWireId", out JsonElement e) ? e : default;
        if (u.ValueKind == JsonValueKind.Number)
        {
            if (!g.Units.Any(x => x.Wire == u.GetInt32())) return Json(400, new { error = $"unit {u.GetInt32()} not found in this event" });
            m.UnitWire = u.GetInt32();
        }
        else { m.UnitWire = null; m.Unit = null; }
        return Json(200, MemberJson(g, m));
    }

    private object Ao(Game g) => new { boundary = g.Boundary, grid = g.Grid, basemap = g.Basemap };

    private HttpResponseMessage SetBoundary(Game g, string body) { g.Boundary = JsonDocument.Parse(body).RootElement.Clone(); return Json(200, Ao(g)); }

    private HttpResponseMessage SetGrid(Game g, string body)
    {
        using JsonDocument d = JsonDocument.Parse(body);
        JsonElement r = d.RootElement;
        string Get(string n, string dflt) => r.TryGetProperty(n, out JsonElement e) && e.ValueKind == JsonValueKind.String ? e.GetString()! : dflt;
        int Int(string n, int dflt) => r.TryGetProperty(n, out JsonElement e) && e.ValueKind == JsonValueKind.Number ? e.GetInt32() : dflt;
        g.Grid = JsonSerializer.SerializeToElement(new
        {
            mode = Get("mode", "None"), cellMeters = Int("cellMeters", 0), originLatE7 = (int?)null, originLonE7 = (int?)null,
            labelPlacement = Get("labelPlacement", "Cell"), labelSize = Get("labelSize", "Medium"), lineWidthPx = Int("lineWidthPx", 2), lineOpacityPct = Int("lineOpacityPct", 55), lineColor = Get("lineColor", "white"),
        });
        return Json(200, Ao(g));
    }

    private HttpResponseMessage SetBasemap(Game g, string body)
    {
        if (string.IsNullOrWhiteSpace(body) || body.Trim() == "null") { g.Basemap = null; return Json(200, Ao(g)); }
        using JsonDocument d = JsonDocument.Parse(body);
        JsonElement r = d.RootElement;
        if (!(r.TryGetProperty("attested", out JsonElement a) && a.ValueKind == JsonValueKind.True)) return Json(400, new { error = "attest", reason = "notAttested" });
        g.Basemap = JsonSerializer.SerializeToElement(new
        {
            name = r.TryGetProperty("name", out JsonElement n) && n.ValueKind == JsonValueKind.String ? n.GetString() : "Event map", tileUrl = r.GetProperty("tileUrl").GetString(),
            attribution = r.TryGetProperty("attribution", out JsonElement at) && at.ValueKind == JsonValueKind.String ? at.GetString() : "",
            minZoom = r.TryGetProperty("minZoom", out JsonElement lo) && lo.ValueKind == JsonValueKind.Number ? lo.GetInt32() : 0,
            maxZoom = r.TryGetProperty("maxZoom", out JsonElement hi) && hi.ValueKind == JsonValueKind.Number ? hi.GetInt32() : 18, attestedAt = Clock.GetUtcNow(),
        });
        return Json(200, Ao(g));
    }

    private HttpResponseMessage AddPoi(Game g, string body)
    {
        JsonElement r = JsonDocument.Parse(body).RootElement.Clone();
        string scope = r.GetProperty("audienceScope").GetString()!;
        int? unit = r.TryGetProperty("audienceUnitWireId", out JsonElement u) && u.ValueKind == JsonValueKind.Number ? u.GetInt32() : null;
        if (scope != "Faction" && (unit is null || g.Units.All(x => x.Wire != unit))) return Json(400, new { error = "unit not found" });
        var poi = new Poi { Wire = g.Pois.Count == 0 ? 1 : g.Pois.Max(x => x.Wire) + 1, Body = r, Scope = scope, UnitWire = unit };
        g.Pois.Add(poi);   // no idempotency key
        return Json(201, PoiJson(poi));
    }

    private object PoiJson(Poi p)
    {
        JsonElement b = p.Body;
        return new
        {
            wireId = p.Wire, icon = b.GetProperty("icon").GetString(), color = b.GetProperty("color").GetInt32(),
            name = b.TryGetProperty("name", out JsonElement n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null,
            affiliation = b.TryGetProperty("affiliation", out JsonElement a) && a.ValueKind == JsonValueKind.String ? a.GetString() : "Unknown",
            latE7 = b.GetProperty("latE7").GetInt32(), lonE7 = b.GetProperty("lonE7").GetInt32(), radiusM = b.GetProperty("radiusM").GetInt32(),
            audience = new { scope = p.Scope, unitWireId = p.UnitWire }, objective = b.GetProperty("objective").GetBoolean(),
            expireT = 0L, retracted = false, authorWireId = b.GetProperty("authorWireId").GetInt32(), createdAt = Clock.GetUtcNow(),
        };
    }

    private HttpResponseMessage ListPois(Game g, string pathAndQuery)
    {
        int asMember = int.Parse(Regex.Match(pathAndQuery, @"asMember=(\d+)").Groups[1].Value);
        Member? me = g.Members.FirstOrDefault(x => x.Wire == asMember);
        if (me is null) return Json(400, new { error = $"asMember {asMember} is not on this event's roster" });
        // A point reaches a member whose unit is the audience unit or below it.
        bool Below(int? memberUnit, int audienceUnit)
        {
            for (int? u = memberUnit; u is not null; u = g.Units.FirstOrDefault(x => x.Wire == u)?.Parent)
                if (u == audienceUnit) return true;
            return false;
        }
        var visible = g.Pois.Where(p => p.Scope == "Faction" || (p.UnitWire is { } w && Below(me.UnitWire, w))).Select(PoiJson).ToList();
        return Json(200, new { asMember, pois = visible });
    }

    private HttpResponseMessage AddZone(Game g, string body)
    {
        JsonElement r = JsonDocument.Parse(body).RootElement;
        var zone = JsonSerializer.SerializeToElement(new
        {
            id = Guid.NewGuid(), type = r.GetProperty("type").GetString(), polygon = r.GetProperty("polygon"),
            fillColorRgb = r.TryGetProperty("fillColorRgb", out JsonElement c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : 0,
            fillOpacityPct = r.TryGetProperty("fillOpacityPct", out JsonElement o) && o.ValueKind == JsonValueKind.Number ? o.GetInt32() : 25,
            label = r.TryGetProperty("label", out JsonElement l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null, createdAt = Clock.GetUtcNow(),
        });
        g.Zones.Add(zone);   // no idempotency key, and no audience
        return Json(201, zone);
    }

    /// <summary>The walk-up codes a game has, for "one invite code with the right caps".</summary>
    public IReadOnlyList<(Guid Id, string Kind, int MaxUses, DateTimeOffset ExpiresAt)> JoinCodes(Guid eventId) { lock (_gate) return Find(eventId).Codes.ToList(); }

    /// <summary>Tracking's rule (TR/JoinCodes.cs): the expiry is the start plus 24 hours; a count over 300 is refused here (the real one cuts it, which the client also guards).</summary>
    private HttpResponseMessage AddJoinCode(Game g, string body)
    {
        JsonElement r = JsonDocument.Parse(body).RootElement;
        string kind = r.TryGetProperty("kind", out JsonElement k) && k.ValueKind == JsonValueKind.String ? k.GetString()! : "invite";
        int uses = r.TryGetProperty("maxUses", out JsonElement m) && m.ValueKind == JsonValueKind.Number ? m.GetInt32() : 1;
        if (uses is < 1 or > 300) return Json(400, new { error = "A code takes 1 to 300 uses.", reason = "badMaxUses" });
        var code = (Guid.NewGuid(), kind, uses, g.StartsAt.AddHours(24));
        g.Codes.Add(code);
        // 200, as the real server answers a made code (found by the contract test, #1306: the fake said 201).
        return Json(200, new { id = code.Item1, code = "WALK-" + code.Item1.ToString("N")[..6], joinUrl = "https://example.invalid/join?c=WALK-" + code.Item1.ToString("N")[..6], expiresAt = code.Item4, maxUses = uses, role = "Soldier", unitId = (Guid?)null, kind });
    }

    /// <summary>#1068: Tracking's end. It cannot be undone and the real route has no reopen, so neither has this.</summary>
    private HttpResponseMessage End(Game g)
    {
        g.State = "Ended";
        return Json(200, Summary(g));
    }

    private HttpResponseMessage AddOrder(Game g, string body)
    {
        JsonElement r = JsonDocument.Parse(body).RootElement;
        string? clientId = r.TryGetProperty("clientId", out JsonElement c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
        if (clientId is not null && g.Orders.TryGetValue(clientId, out JsonElement already)) return Json(200, already);   // the idempotency key
        var order = JsonSerializer.SerializeToElement(new
        {
            wireId = g.Orders.Count + 1, poiWireId = (int?)null, text = r.GetProperty("text").GetString(), audience = new { scope = r.GetProperty("audienceScope").GetString(), unitWireId = (int?)null },
            expireT = 0L, retracted = false, authorWireId = r.GetProperty("authorWireId").GetInt32(), createdAt = Clock.GetUtcNow(), myAck = (string?)null,
        });
        g.Orders[clientId ?? Guid.NewGuid().ToString()] = order;
        return Json(201, order);
    }

    private static HttpResponseMessage Json(int status, object body) =>
        new((HttpStatusCode)status) { Content = new StringContent(JsonSerializer.Serialize(body, Web), Encoding.UTF8, "application/json") };
}
