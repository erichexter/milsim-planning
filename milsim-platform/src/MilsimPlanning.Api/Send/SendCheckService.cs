using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Maps;
using MilsimPlanning.Api.Radio;

namespace MilsimPlanning.Api.Send;

/// <summary>
/// One line of the check. <c>State</c>: <c>ok</c>, <c>warn</c> (to look at, does not block) or <c>fail</c>
/// (blocks the send). <c>ActionPath</c> is relative to the plan (<c>roster</c>), like the overview's.
/// <c>Items</c> are the people or things behind a count, so "sent with no role" names them.
/// </summary>
public sealed record SendCheckRow(string Key, string State, string Title, string Detail, string? ActionLabel, string? ActionPath, IReadOnlyList<string> Items);

/// <summary>One thing Tracking's game gets, in the right-hand column of G01.</summary>
public sealed record SendPreviewItem(string Key, string Title, string Detail);

/// <summary>One thing that stays in Planning, and what exactly is held back when Planning can count it.</summary>
public sealed record SendNotSent(string Key, string Label, string? Detail);

/// <summary>
/// How ready the side is, as My plans and the check both say it: "1 of 7 ready" while a required row is
/// not ok, "Ready" when all are, and "Ready · 2 to look at" when all are and recommended rows are open.
/// </summary>
public sealed record SendReadiness(int RequiredTotal, int RequiredReady, int ToLookAt, string Text);

/// <summary>
/// <c>EveningLabel</c> is the evening before the start as G02 says it ("Fri Dec 11, 18:00"), or null when the
/// plan has no start or zone yet; <c>EveningPassed</c> is true when that time is already behind us, so the
/// screen does not offer a schedule the server would refuse.
/// </summary>
public sealed record SendHeading(string SideName, string ShortName, string EventName, string OpforName, string? EveningLabel = null, bool EveningPassed = false);

public sealed record SendCheck(
    SendHeading Heading, SendReadiness Readiness, bool CanSend,
    IReadOnlyList<SendCheckRow> Required, IReadOnlyList<SendCheckRow> Recommended,
    IReadOnlyList<SendPreviewItem> Preview, IReadOnlyList<SendNotSent> NotSent);

/// <summary>
/// The roster merge into an owned game: people added, people changed, people already right, people Tracking
/// keeps at a higher role, people only Tracking has (left alone), and callsign problems that block the send.
/// </summary>
public sealed record MergePreview(Guid GameId, string GameName, int Added, int Updated, int Unchanged, int KeptHigherRole,
    int OnlyInTracking, int OwnerSkipped, IReadOnlyList<string> Problems);

/// <summary>A Tracking game the sender owns, for "Send into a game you own" (Q23).</summary>
public sealed record OwnedGame(Guid Id, string Name, DateTimeOffset StartsAt, string State, int MemberCount);

/// <summary>
/// The send check and preview, board G01 (#1050): what must be right before Planning makes a game in
/// Tracking, what is worth a look, what Tracking will get, and what stays behind.
///
/// <para><b>ONE SOURCE, THREE READERS.</b> The G01 screen, the My plans readiness bar and the MCP tool
/// <c>get_send_readiness</c> all read <see cref="CheckAsync"/>, so they cannot disagree about whether a
/// side is ready or how many things to look at. The map rows come from <see cref="MapCheckService"/>
/// (the same rows <c>validate_map</c> gives), the radio conflicts from the radio planner the Radio page
/// uses, and the limits from <see cref="TrackingCaps"/>, which the Tracking client enforces on send.
/// So a check that passes here is a send that Tracking's limits will not refuse.</para>
///
/// <para><b>WHAT IS LEFT OUT ON PURPOSE</b> (a number Planning cannot compute is not shown): "players with no
/// BLUFOR account" (Tracking owns the accounts; Planning only knows who signed in to Planning). The Event
/// briefing IS listed: since #1249 the first send carries it, and a preview that leaves out a sent part is wrong.</para>
/// </summary>
public sealed class SendCheckService(
    AppDbContext db, IPlanAccess access, MapCheckService mapCheck, RadioService radio, ITrackingApi tracking,
    IHttpContextAccessor http, ICurrentUser me, TimeProvider clock, PlayerEmailService playerEmails)
{
    /// <summary>Tracking's cap on a code's uses, and the walk-up allowance on top of the roster (README step 7).</summary>
    public const int WalkUpMaxUses = TrackingCaps.JoinCodeMaxUses;
    public const double WalkUpExtra = 0.10;

    public async Task<SendCheck> CheckAsync(Guid planId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        return await BuildAsync(planId, ct);
    }

    /// <summary>
    /// The same check, for the scheduler (#1054), which has no signed-in person. It checks nobody's access:
    /// the job it works for says whose plan it is. Server only; no route calls it.
    /// </summary>
    public Task<SendCheck> CheckForSchedulerAsync(Guid planId, CancellationToken ct = default) => BuildAsync(planId, ct);

    /// <summary>The readiness alone, for a row on My plans. The caller has already shown they lead this plan.</summary>
    public async Task<SendReadiness> ReadinessForLeaderAsync(Guid planId, CancellationToken ct = default) =>
        (await BuildAsync(planId, ct)).Readiness;

    /// <summary>
    /// The Tracking games the sender owns that have not ended, from THEIR Tracking session: a game
    /// belongs to the account that owns it, so only the sender's own session can list theirs. Session only.
    /// </summary>
    public async Task<IReadOnlyList<OwnedGame>> OwnedGamesAsync(Guid planId, CancellationToken ct = default, TrackingToken? senderToken = null)
    {
        TrackingToken token = await BearerAsync(planId, senderToken, ct);
        IReadOnlyList<TrackingMine> mine = await tracking.GetMineAsync(token, includeRemoved: false, ct);
        return mine.Where(g => g.OwnerIsMe && !string.Equals(g.State, "Ended", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(g => g.StartsAt)
            .Select(g => new OwnedGame(g.Id, g.Name, g.StartsAt, g.State, g.MemberCount))
            .ToList();
    }

    /// <summary>
    /// The Tracking access to read with. A person in a session uses their own bearer. An assistant has no
    /// session, so its caller passes the sender's own stored token (#1058): still the sender's, so it still
    /// sees only the games the sender owns. The caller must still be staff on the plan either way.
    /// </summary>
    private async Task<TrackingToken> BearerAsync(Guid planId, TrackingToken? senderToken, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        if (senderToken is { } given) return given;
        if (me.IsApiToken) throw new InteractiveSessionRequiredException();
        string? header = http.HttpContext?.Request.Headers.Authorization;
        if (header is null || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) throw new InteractiveSessionRequiredException();
        return new TrackingToken(header["Bearer ".Length..]);
    }

    // ── The merge preview ───────────────────────────────────────────────────────────────────────

    /// <summary>
    /// What sending into the owned game <paramref name="gameId"/> will do to its roster, counted by the same
    /// merge the send job runs (<see cref="TrackingSendPlan.MergeRoster"/>), so the numbers shown are the
    /// numbers Tracking answers. Reads only; session only, and only a game the sender owns.
    /// </summary>
    public async Task<MergePreview> MergePreviewAsync(Guid planId, Guid gameId, CancellationToken ct = default, TrackingToken? senderToken = null)
    {
        TrackingToken token = await BearerAsync(planId, senderToken, ct);
        TrackingMine game = (await tracking.GetMineAsync(token, includeRemoved: false, ct))
            .FirstOrDefault(g => g.Id == gameId && g.OwnerIsMe && !string.Equals(g.State, "Ended", StringComparison.OrdinalIgnoreCase))
            ?? throw new ApiProblemException(400, "notYourGame", "That Tracking game is not one you own, or it has ended.");
        (List<TrackingRosterRow> rows, List<string> problems) = await SendRosterRows.BuildAsync(db, planId, me.Email, ct);
        IReadOnlyList<TrackingMember> roster = await TrackingUnitLabels.ReadRosterAsync(tracking, token, gameId, ct);
        // The co-leaders go through the same merge as the job runs on them (#1269), so a co-leader the send would
        // change shows here. Two merges, as in the job: a co-leader row keeps its callsign and unit at a higher role.
        List<TrackingRosterRow> coRows = SendRosterRows.CoLeaderRows((await SendRosterRows.CoLeadersAsync(db, planId, me.AccountId, me.Email, ct)).Select(c => (c.Email, c.Callsign)));
        TrackingSendPlan.RosterMerge m = TrackingSendPlan.MergeRoster(rows, roster, game.MyWireId);
        TrackingSendPlan.RosterMerge c = TrackingSendPlan.MergeRoster(coRows, roster, game.MyWireId, keepNameAndUnitOnHigherRole: true);
        int onlyInTracking = TrackingSendPlan.MergeRoster([.. rows, .. coRows], roster, game.MyWireId).OnlyInTracking;
        return new MergePreview(game.Id, game.Name, m.Added + c.Added, m.Updated + c.Updated, m.Unchanged + c.Unchanged,
            m.KeptHigherRole + c.KeptHigherRole, onlyInTracking, m.OwnerSkipped, problems);
    }

    // ── The check ────────────────────────────────────────────────────────────────────────────────

    private async Task<SendCheck> BuildAsync(Guid planId, CancellationToken ct)
    {
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);
        string side = plan.ShortName ?? plan.SideName;

        var players = await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId && p.Status == RosterStatus.OnTheSide)
            .Select(p => new Player(p.Name, p.Email, p.Callsign, p.AccountId, p.SquadId, p.PlatoonId, p.UnitRole, p.IsTracker))
            .ToListAsync(ct);
        List<Player> sent = players.Where(p => p.Email is not null).ToList();
        int places = players.Count - sent.Count;

        Dictionary<Guid, Account> accounts = await db.Accounts.AsNoTracking()
            .Where(a => players.Select(p => p.AccountId).Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        bool Confirmed(Player p) => p.AccountId is { } id && accounts.TryGetValue(id, out Account? a) && a.IsEmailConfirmed;

        MapCheck map = await mapCheck.CheckTrustedAsync(planId, ct);   // every caller of BuildAsync has checked access, or is the scheduler
        SendCheckRow FromMap(string key, string? action, string? path)
        {
            MapCheckRow r = map.Rows.Single(x => x.Key == key);
            return new SendCheckRow(key, r.State, r.Title, r.Detail, r.State == "ok" ? null : action, r.State == "ok" ? null : path, []);
        }

        List<SendCheckRow> required =
        [
            FromMap("ao", "Draw it", "map/edit"),
            FactsRow(plan),
            await CoLeadersRowAsync(planId, ct),
            FromMap("tileTest", "Open map", "map"),
            FromMap("pack", "Open map", "map"),
            CallsignsRow(sent),
            FromMap("names", "Open units", "roster"),
            WalkUpRow(players.Count),
            StoreLinksRow(),
        ];

        var recommended = new List<SendCheckRow>();
        List<Player> noSquad = sent.Where(p => p.SquadId is null && !(p.PlatoonId is not null && p.Unit == UnitRole.PlatoonLeader)).ToList();
        if (noSquad.Count > 0)
            recommended.Add(new("noSquad", "warn", $"{Count(noSquad.Count, "player")} not in a squad",
                "They join without a unit. You or a co-leader place them in Tracking.", "Assign", "roster", Names(noSquad)));
        List<Player> unconfirmed = sent.Where(p => !Confirmed(p)).ToList();
        if (unconfirmed.Count > 0)
            recommended.Add(new("unconfirmed", "warn", $"{Count(unconfirmed.Count, "email")} not confirmed",
                "Sent as players with no role, and we send them no email, until they confirm.", "Remind", "roster", Names(unconfirmed)));
        if (await TrackersRowAsync(plan, sent, ct) is { } trackers) recommended.Add(trackers);
        if (places > 0)
            recommended.Add(new("places", "warn", $"{Count(places, "place")} not claimed", "Names with no email are not sent.", "Claims", "recruiting/places", []));
        /* A zone for one platoon or squad cannot be sent: Tracking's zones have no audience, so it would show to everybody. */
        int unitZones = await db.MapZones.CountAsync(z => z.FactionPlanId == planId && !z.LeadersOnly && z.AudienceScope != AudienceScope.Faction, ct);
        if (unitZones > 0)
            recommended.Add(new("unitZones", "warn", $"{Count(unitZones, "zone")} for one platoon or squad {(unitZones == 1 ? "is" : "are")} not sent",
                "Tracking zones have no audience, so they would show to everyone. They stay in Planning.", "Open map", "map/edit", []));
        foreach (RadioConflict c in await radio.ConflictsForAsync(planId, ct))
            recommended.Add(c.Marshal
                ? new($"radio:{c.ChannelLabel}", "warn", $"{string.Join(" and ", c.Nets)} {(c.Nets.Count == 1 ? "is" : "are")} on {c.ChannelLabel}, the event's marshal net",
                    "Keep clear of the marshals. Move it to another channel.", "Fix", "radio", [])
                : new($"radio:{c.ChannelLabel}", "warn", $"{c.ChannelLabel} is used by {NumberWord(c.Nets.Count)} {side} nets",
                    $"{JoinNames(c.Nets)}.", "Fix", "radio", []));

        /* A required row blocks only when it FAILS. A map pack over Tracking's 12,000-tile warning is a
         * "warn" in a required row: the send can go, so it counts as ready, and it is one to look at. */
        int ready = required.Count(r => r.State != "fail");
        int toLookAt = recommended.Count(r => r.State == "warn") + required.Count(r => r.State == "warn");
        var readiness = new SendReadiness(required.Count, ready, toLookAt, ReadinessText(ready, required.Count, toLookAt));

        return new SendCheck(
            new SendHeading(plan.SideName, side, plan.EventName, plan.OpforName,
                SendSchedule.EveningBefore(plan) is { } eve && plan.TimeZone is { Length: > 0 } tz ? SendSchedule.Label(eve, tz) : null,
                SendSchedule.EveningBefore(plan) is { } e2 && e2 <= clock.GetUtcNow()), readiness, ready == required.Count,
            required, recommended, await PreviewAsync(plan, side, sent, ct), await NotSentAsync(plan, places, ct));
    }

    /// <summary>
    /// The one wording of readiness (#992): "1 of 7 ready" until every required row is ok, then "Ready", and
    /// "Ready · 2 to look at" when recommended rows are open. My plans, G01 and the MCP tool all say it
    /// this way, so the same count is never phrased two ways.
    /// </summary>
    public static string ReadinessText(int ready, int total, int toLookAt) =>
        ready < total ? $"{ready} of {total} ready" : toLookAt > 0 ? $"Ready · {toLookAt} to look at" : "Ready";

    private sealed record Player(string Name, string? Email, string? Callsign, Guid? AccountId, Guid? SquadId, Guid? PlatoonId, UnitRole Unit, bool IsTracker);

    /// <summary>
    /// Squads with nobody expected to run Tracking (#1207). It is a "warn" and never a "fail": the send never
    /// waits on people who will not run Tracking. Absent when every player runs it, or every squad has one.
    /// </summary>
    private async Task<SendCheckRow?> TrackersRowAsync(FactionPlan plan, List<Player> sent, CancellationToken ct)
    {
        if (plan.TrackingRunners == TrackingRunners.EveryPlayer) return null;
        var squads = await db.Squads.AsNoTracking().Where(s => s.Platoon.FactionPlanId == plan.Id)
            .OrderBy(s => s.Platoon.Order).ThenBy(s => s.Order).Select(s => new { s.Id, s.Name, Platoon = s.Platoon.Name }).ToListAsync(ct);
        TrackingCoverageView cover = TrackingRunnersPolicy.Coverage(plan.TrackingRunners, squads.Select(s => (s.Id, s.Name, s.Platoon)),
            [.. sent.Select(p => new TrackingRunnersPolicy.Member(Guid.Empty, p.Name, p.Callsign, p.Email, p.SquadId, p.Unit, p.IsTracker))], null);
        List<string> none = cover.Squads.Where(r => !r.Covered).Select(r => r.Leader is { } l ? $"{r.Squad}: ask {l}" : $"{r.Squad}: no squad leader").ToList();
        if (none.Count == 0) return null;
        return new("trackers", "warn", $"{Count(none.Count, "squad")} with no tracker",
            plan.TrackingRunners == TrackingRunners.LeadersOnly ? "Add a squad leader with an email. Tracking shows squads by their leaders." : "Add a squad leader, or mark a player as the squad's tracker.",
            "Assign", "roster", none.Take(10).ToList());
    }

    private static SendCheckRow FactsRow(FactionPlan p)
    {
        const string title = "Game start and end";
        var missing = new List<string>();
        if (p.StartsOn is null) missing.Add("start date");
        if (p.StartsAtTime is null) missing.Add("start time");
        if (string.IsNullOrWhiteSpace(p.TimeZone)) missing.Add("time zone");
        if (p.EndsOn is null) missing.Add("end date");
        if (p.EndsAtTime is null) missing.Add("end time");
        if (missing.Count > 0)
            return new("facts", "fail", title, $"Add the {JoinNames(missing)}. Tracking needs a start, and the end stays in Planning.", "Edit", "settings", []);
        string zone = ZoneName(p.TimeZone!);
        return new("facts", "ok", title, $"{Moment(p.StartsOn!.Value, p.StartsAtTime!.Value)} – {Moment(p.EndsOn!.Value, p.EndsAtTime!.Value)}, {zone}", null, null, []);
    }

    private async Task<SendCheckRow> CoLeadersRowAsync(Guid planId, CancellationToken ct)
    {
        const string title = "Co-leaders' emails confirmed";
        var staff = await db.FactionStaff.AsNoTracking().Where(s => s.FactionPlanId == planId && s.Role == StaffRole.CoLeader)
            .Select(s => s.AccountId).ToListAsync(ct);
        if (staff.Count == 0) return new("coLeaders", "ok", title, "No co-leaders yet. Only the sender goes in as the leader.", null, null, []);

        Dictionary<Guid, Account> accounts = await db.Accounts.AsNoTracking().Where(a => staff.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        Dictionary<Guid, string?> callsigns = await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId && p.AccountId != null && p.Callsign != null && staff.Contains(p.AccountId.Value))
            .GroupBy(p => p.AccountId!.Value).Select(g => new { Id = g.Key, Callsign = g.Max(p => p.Callsign) })
            .ToDictionaryAsync(x => x.Id, x => x.Callsign, ct);
        string NameOf(Guid id) => callsigns.GetValueOrDefault(id)
            ?? accounts.GetValueOrDefault(id)?.DisplayName?.Split(' ')[0]
            ?? accounts.GetValueOrDefault(id)?.Email?.Split('@')[0] ?? "A co-leader";

        List<Guid> unconfirmed = staff.Where(id => !(accounts.TryGetValue(id, out Account? a) && a.IsEmailConfirmed)).ToList();
        return unconfirmed.Count == 0
            ? new("coLeaders", "ok", title, $"{JoinNames(staff.Select(NameOf))} confirmed. Roles go only to confirmed emails.", null, null, [])
            : new("coLeaders", "fail", title,
                $"{JoinNames(unconfirmed.Select(NameOf))} {(unconfirmed.Count == 1 ? "has" : "have")} not confirmed. Roles go only to confirmed emails.",
                "Open settings", "settings", []);
    }

    private static SendCheckRow CallsignsRow(List<Player> sent)
    {
        const string title = "Callsigns unique and storable";
        var items = new List<string>();
        foreach (Player p in sent.Where(p => string.IsNullOrWhiteSpace(p.Callsign)))
            items.Add($"{p.Name} has no callsign");
        foreach (Player p in sent.Where(p => !string.IsNullOrWhiteSpace(p.Callsign) && TrackingCaps.Callsign("callsign", p.Callsign) is not null))
            items.Add($"{p.Callsign!.Trim()} cannot be stored in Tracking: {Reason(TrackingCaps.Callsign("callsign", p.Callsign)!)}");
        foreach (var g in sent.Where(p => !string.IsNullOrWhiteSpace(p.Callsign))
                     .GroupBy(p => MilsimPlanning.Import.Rules.CallsignRules.NormalizeForComparison(p.Callsign!)).Where(g => g.Count() > 1))
            items.Add($"{g.First().Callsign!.Trim()} is used by {g.Count()} players");

        return items.Count == 0
            ? new("callsigns", "ok", title, $"{sent.Count} checked, all unique", null, null, [])
            : new("callsigns", "fail", title, $"{Count(items.Count, "callsign")} to fix. The send waits until every callsign is unique and storable.", "Fix", "roster", items.Take(10).ToList());
    }

    private static string Reason(CapViolation v) => v.Message.TrimEnd('.').ToLowerInvariant().Replace("a callsign ", "");

    /// <summary>The size of the walk-up code for a roster: roster + 10%, at least 1, at most Tracking's cap. The check and the send use this one function.</summary>
    public static int WalkUpUses(int roster) => Math.Clamp(WalkUpWanted(roster), 1, WalkUpMaxUses);
    
    /// <summary>
    /// Whole-number arithmetic on purpose: 100 * 1.1 is 110.00000000000001 in floating point, and rounding
    /// that up asked for 111 uses for a roster of 100. Ten percent more, rounded up, is (11n + 9) / 10.
    /// </summary>
    private static int WalkUpWanted(int roster) => (int)(((long)roster * 11 + 9) / 10);

    private static SendCheckRow WalkUpRow(int roster)
    {
        const string title = "Walk-up code fits";
        int wanted = WalkUpWanted(roster);
        int uses = WalkUpUses(roster);
        string detail = $"Invite code: {uses} uses (roster + 10%, max {WalkUpMaxUses})";
        return new("walkUp", "ok", title, wanted > WalkUpMaxUses ? $"{detail}. The side is bigger than that; the rest sign in with their emails." : detail, null, null, []);
    }

    /// <summary>
    /// The two store links the player email carries (#1274). The last part of a send mails the players and
    /// stops with no links, AFTER the game is in Tracking. So the check refuses first: a send that cannot
    /// finish must not start. A leader cannot set the links (they are server settings), so there is no
    /// action button; the detail says who can.
    /// </summary>
    private SendCheckRow StoreLinksRow()
    {
        const string title = "App Store and Google Play links set";
        return playerEmails.StoreLinks() is not null
            ? new("storeLinks", "ok", title, "The player email carries both store links.", null, null, [])
            : new("storeLinks", "fail", title, "The player email needs the App Store and Google Play links, and the server has none. Tell support to set them.", null, null, []);
    }

    // ── The preview ──────────────────────────────────────────────────────────────────────────────

    private async Task<IReadOnlyList<SendPreviewItem>> PreviewAsync(FactionPlan p, string side, List<Player> sent, CancellationToken ct)
    {
        string start = p.StartsOn is { } d && p.StartsAtTime is { } t ? Moment(d, t) : "not set";
        string? codeUntil = p.StartsOn is { } sd && p.StartsAtTime is { } st ? Moment(sd.AddDays(1), st) : null;
        bool hasMap = p.AoBoundaryGeoJson is not null;
        int points = await db.MapPois.CountAsync(x => x.FactionPlanId == p.Id && !x.LeadersOnly, ct);
        int zones = await db.MapZones.CountAsync(x => x.FactionPlanId == p.Id && !x.LeadersOnly, ct);
        string layer = p.BasemapJson is null ? "Satellite" : "your event map";
        // The same sections the send job's briefing part reads (SendJobExecutor.BriefingAsync): marked "In the Event
        // briefing", never "co-leaders only", and only the published ones are sent.
        var marked = await db.InfoSections.AsNoTracking()
            .Where(s => s.FactionPlanId == p.Id && s.InTracking && s.PublishedAudience != BriefingAudience.CoLeaders)
            .Select(s => new { Published = s.PublishedAt != null, s.PublishedAudience, Files = s.Attachments.Count }).ToListAsync(ct);
        var sentSections = marked.Where(s => s.Published).ToList();
        int forEveryone = sentSections.Count(s => s.PublishedAudience == BriefingAudience.Everyone);
        int forLeaders = sentSections.Count - forEveryone;
        int files = sentSections.Where(s => s.PublishedAudience == BriefingAudience.Everyone).Sum(s => s.Files);
        int unpublished = marked.Count - sentSections.Count;
        string briefing = sentSections.Count == 0
            ? marked.Count == 0
                ? "Nothing: no section is marked \"In the Event briefing\"."
                : $"Nothing: {Count(marked.Count, "section")} marked \"In the Event briefing\" but not published."
            : string.Join(" ", new[]
            {
                $"{Count(sentSections.Count, "section")}: {forEveryone} for everyone, {forLeaders} for leaders only.",
                files > 0 ? $"{Count(files, "file")} from the sections for everyone." : null,
                unpublished > 0 ? $"{Count(unpublished, "marked section")} not published, so not sent." : null,
            }.OfType<string>());

        return
        [
            new("game", $"1 game: {p.EventName} · {side}",
                $"Owned by the sender. Only {side} ({p.SideName}): {p.OpforName} is not in it and never needs BLUFOR."),
            new("start", "Start time", $"{start}. The end time and the time zone stay in Planning."),
            new("coLeaders", "Co-leaders", "The sender as owner and Faction leader; each co-leader as Faction leader, once their email is confirmed."),
            new("roster", "Units and roster", $"{side}'s platoons and squads; {Count(sent.Count, "player")} with callsign and unit. Leader roles only for confirmed emails."),
            new("map", "Map", hasMap
                ? $"{side}'s AO, {layer} base layer, {Count(points, "point")} and {Count(zones, "zone")} for everyone, a platoon or a squad."
                : "No AO drawn yet."),
            new("briefing", "Event briefing", briefing),
            new("runners", "Who runs Tracking", p.TrackingRunners switch
            {
                TrackingRunners.EveryPlayer => "Every player.",
                TrackingRunners.LeadersOnly => "Leaders only: squad leaders and up.",
                _ => "At least one per squad: squad leaders, and anyone you mark as a tracker.",
            }),
            new("firstOrder", "First order", $"\"{TrackingSendPlan.FirstOrderLead}\" A plain order with a link to the help page, sent after everything else."),
            new("emails", "Emails and walk-up code",
                (p.TrackingRunners == TrackingRunners.EveryPlayer
                    ? "Planning emails each player: app links and how to sign in (resend for each player)."
                    : "Planning emails the people who run Tracking the app links and how to sign in. Everybody else gets the event email, and the app is optional for them.") + (codeUntil is null ? "" : $" One invite-kind code for walk-ups, until {codeUntil}.")),
        ];
    }

    /// <summary>
    /// What stays in Planning, in G09's order and words (the note under the handoff table). Each one is
    /// always listed, so a leader sees the whole promise; a detail appears when Planning can count it.
    /// </summary>
    public static readonly (string Key, string Label)[] NotSentCategories =
    [
        ("emergencyContacts", "Emergency contacts"),
        ("ticketNumbers", "Ticket numbers"),
        ("joinAnswers", "Join answers"),
        ("changeRequests", "Change requests"),
        ("announcements", "Announcements"),
        ("traceLayer", "The trace layer"),
        ("leadersOnlyPoints", "Leaders-only points"),
        ("coLeadersOnlySections", "Co-leaders-only sections"),
        ("unclaimedPlaces", "Unclaimed places"),
    ];

    private async Task<IReadOnlyList<SendNotSent>> NotSentAsync(FactionPlan p, int places, CancellationToken ct)
    {
        string? trace = await db.MapTraceLayers.AsNoTracking().Where(t => t.FactionPlanId == p.Id).Select(t => t.FileName).FirstOrDefaultAsync(ct);
        List<string> points = await db.MapPois.AsNoTracking().Where(x => x.FactionPlanId == p.Id && x.LeadersOnly).OrderBy(x => x.WireId)
            .Select(x => x.Name ?? x.Icon.ToString()).ToListAsync(ct);
        int zones = await db.MapZones.CountAsync(x => x.FactionPlanId == p.Id && x.LeadersOnly, ct);
        int requests = await db.RosterChangeRequests.CountAsync(r => r.FactionPlanId == p.Id, ct);
        int blasts = await db.NotificationBlasts.CountAsync(b => b.FactionPlanId == p.Id, ct);

        string? Detail(string key) => key switch
        {
            "traceLayer" => trace,
            "leadersOnlyPoints" => points.Count == 0 && zones == 0 ? null
                : string.Join(", ", new[] { points.Count > 0 ? $"{Count(points.Count, "point")}: {string.Join(", ", points.Take(5))}" : null, zones > 0 ? Count(zones, "zone") : null }.OfType<string>()),
            "unclaimedPlaces" => places > 0 ? Count(places, "place") : null,
            "changeRequests" => requests > 0 ? Count(requests, "request") : null,
            "announcements" => blasts > 0 ? Count(blasts, "announcement") : null,
            _ => null,
        };
        return NotSentCategories.Select(c => new SendNotSent(c.Key, c.Label, Detail(c.Key))).ToList();
    }

    // ── Words ────────────────────────────────────────────────────────────────────────────────────

    private static string Moment(DateOnly d, TimeOnly t) =>
        d.ToDateTime(t).ToString("ddd MMM d, HH:mm", CultureInfo.InvariantCulture);

    private static string ZoneName(string iana) => iana switch
    {
        "America/Chicago" => "Central",
        "America/New_York" => "Eastern",
        "America/Denver" or "America/Phoenix" => "Mountain",
        "America/Los_Angeles" => "Pacific",
        "America/Anchorage" => "Alaska",
        "Pacific/Honolulu" => "Hawaii",
        _ => iana,
    };

    private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";
    private static string NumberWord(int n) => n switch { 2 => "two", 3 => "three", 4 => "four", _ => n.ToString(CultureInfo.InvariantCulture) };
    private static IReadOnlyList<string> Names(List<Player> p) => p.Select(x => string.IsNullOrWhiteSpace(x.Callsign) ? x.Name : x.Callsign!.Trim()).Take(10).ToList();

    /// <summary>"A", "A and B", "A, B and C".</summary>
    private static string JoinNames(IEnumerable<string> names)
    {
        List<string> l = names.ToList();
        return l.Count <= 1 ? string.Concat(l) : $"{string.Join(", ", l.Take(l.Count - 1))} and {l[^1]}";
    }
}
