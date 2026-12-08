using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Send;

public sealed record SentUnit(Guid Id, string Kind, string Name);
public sealed record SentPlayer(string Email, string Callsign, string? Unit, Guid? UnitId, string Role);
/// <summary>A co-leader as a send put them in Tracking (#1292). Kept in the baseline so a later add or removal shows on G06.</summary>
public sealed record SentCoLeader(string Email, string Callsign, string Name);
public sealed record SentPoint(Guid Id, string Name, string Icon, int LatE7, int LonE7, int RadiusM, string Audience, Guid? AudienceUnitId, bool Objective);
public sealed record SentZone(Guid Id, string Label, string Type, string Polygon, string Audience);
public sealed record SentSection(Guid Id, string Title, string BodyHash, string Audience);

/// <summary>
/// What Tracking holds for a side, as Planning knows it (#1064, board G06). It is written when a send
/// finishes, and again whenever the plan is read, and the difference of the two is "what changed since the
/// last send". It holds only what a send puts in Tracking, so it is the one place that decides what counts.
///
/// <para><b>ONLY WHAT IS SENT.</b> A point or zone for "Leaders" and a briefing section for co-leaders only
/// never go to Tracking (README step 4 and 5), so they are not here, and so a change to one can never appear
/// as an update. A place nobody claimed (no email) is not sent either, and is not here.</para>
///
/// <para><b>UNITS BY ID, NOT BY NAME.</b> A renamed squad changes the unit label of every player in it, and the
/// audience words of every point for it. Players and points are compared by the unit's id, so a rename is one
/// row and not one change for each member and point.</para>
/// </summary>
public sealed record SentState(
    string SenderEmail, DateOnly? StartsOn, TimeOnly? StartsAt, string? Zone,
    List<SentUnit> Units, List<SentPlayer> Players, List<string> Leaders,
    string? Ao, string Grid, string? Basemap,
    List<SentPoint> Points, List<SentZone> Zones, List<SentSection> Sections,
    List<SentCoLeader>? CoLeaders = null,
    List<string>? Removed = null)
{
    /// <summary>
    /// Emails Planning itself revoked in an update (#1291). It is the only evidence that a removal was Planning's: a later "add"
    /// may un-revoke these and nobody else. A snapshot from before this was kept has none, so it un-revokes nobody.
    /// </summary>
    public IReadOnlyList<string> PlanningRemoved => Removed ?? [];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Null for a job sent before this was kept, or text that does not read: the caller then has no baseline.</summary>
    public static SentState? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<SentState>(json, Json); }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// The side as a send would put it in Tracking right now. <paramref name="senderEmail"/> is the sender of
    /// the baseline job, so both sides of a comparison leave the same person out of the roster.
    /// </summary>
    public static async Task<SentState> BuildAsync(AppDbContext db, FactionPlan plan, string senderEmail, CancellationToken ct)
    {
        (List<TrackingRosterRow> rows, _) = await SendRosterRows.BuildAsync(db, plan.Id, senderEmail, ct);
        List<Platoon> platoons = await db.Platoons.AsNoTracking().Include(p => p.Squads).Where(p => p.FactionPlanId == plan.Id).OrderBy(p => p.Order).ToListAsync(ct);
        var units = new List<SentUnit>();
        var names = new Dictionary<Guid, string>();
        foreach (Platoon p in platoons)
        {
            units.Add(new SentUnit(p.Id, "Platoon", p.Name));
            names[p.Id] = p.Name;
            foreach (Squad s in p.Squads.OrderBy(x => x.Order)) { units.Add(new SentUnit(s.Id, "Squad", s.Name)); names[s.Id] = s.Name; }
        }

        // The unit of each person, by id. The email is Tracking's key, so it is ours.
        string[] emails = [.. rows.Select(r => r.Email.ToLowerInvariant())];
        Dictionary<string, Guid?> unitOf = (await db.EventPlayers.AsNoTracking()
                .Where(p => p.FactionPlanId == plan.Id && p.Status == RosterStatus.OnTheSide && p.Email != null && emails.Contains(p.Email.ToLower()))
                .Select(p => new { Email = p.Email!.ToLower(), Unit = p.SquadId ?? p.PlatoonId }).ToListAsync(ct))
            .GroupBy(p => p.Email).ToDictionary(g => g.Key, g => g.First().Unit);
        List<SentPlayer> players = [.. rows.OrderBy(r => r.Email, StringComparer.Ordinal)
            .Select(r => new SentPlayer(r.Email.ToLowerInvariant(), r.Callsign, r.Unit, unitOf.GetValueOrDefault(r.Email.ToLowerInvariant()), r.Role))];

        // Who a roster leaves out because they lead (the sender and the co-leaders). Somebody who becomes a co-leader
        // drops out of the player rows, and that is not a removal from the game.
        List<string> leaders = [.. (await db.FactionStaff.AsNoTracking().Where(s => s.FactionPlanId == plan.Id)
                .Join(db.Accounts, s => s.AccountId, a => a.Id, (s, a) => a.Email).ToListAsync(ct))
            .Select(e => e.ToLowerInvariant()).Append(senderEmail.ToLowerInvariant()).Distinct().Order()];

        string side = plan.ShortName ?? plan.SideName;
        // LEADERS-ONLY NEVER GOES: dropped before anything else reads the list, the same filter the send job uses.
        List<MapPoi> pois = await db.MapPois.AsNoTracking().Where(x => x.FactionPlanId == plan.Id && !x.LeadersOnly && !x.Retracted).OrderBy(x => x.WireId).ToListAsync(ct);
        List<MapZone> zones = await db.MapZones.AsNoTracking().Where(x => x.FactionPlanId == plan.Id && !x.LeadersOnly && x.AudienceScope == AudienceScope.Faction)
            .OrderBy(x => x.CreatedAt).ToListAsync(ct);
        string Audience(AudienceScope scope, Guid? unitId) =>
            scope == AudienceScope.Faction ? $"everyone on {side}" : unitId is { } id && names.TryGetValue(id, out string? n) ? n : "one unit";

        List<InfoSection> sections = await db.InfoSections.AsNoTracking()
            .Where(s => s.FactionPlanId == plan.Id && s.InTracking && s.PublishedAt != null && s.PublishedAudience != BriefingAudience.CoLeaders)
            .OrderBy(s => s.Order).ToListAsync(ct);

        return new SentState(
            senderEmail.ToLowerInvariant(), plan.StartsOn, plan.StartsAtTime, plan.TimeZone, units, players, leaders,
            plan.AoBoundaryGeoJson, $"{plan.GridMode}|{plan.GridCellMeters}|{plan.GridOriginLatE7}|{plan.GridOriginLonE7}", plan.BasemapJson,
            [.. pois.Select(p => new SentPoint(p.Id, p.Name ?? p.Icon.ToString(), p.Icon.ToString(), p.LatE7, p.LonE7, p.RadiusM, Audience(p.AudienceScope, p.AudienceUnitId), p.AudienceScope == AudienceScope.Faction ? null : p.AudienceUnitId, p.IsObjective))],
            [.. zones.Select(z => new SentZone(z.Id, z.Label ?? z.Type.ToString(), z.Type.ToString(), z.PolygonJson, Audience(z.AudienceScope, z.AudienceUnitId)))],
            [.. sections.Select(s => new SentSection(s.Id, s.PublishedTitle ?? s.Title, Hash($"{s.PublishedBodyMarkdown}|{s.PublishedAudience}"), s.PublishedAudience.ToString()))],
            // Null in a baseline saved before #1292: there is nothing to compare with, so no co-leader change is shown for it.
            await SendRosterRows.CoLeadersAsync(db, plan.Id, null, senderEmail, ct));
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
}
