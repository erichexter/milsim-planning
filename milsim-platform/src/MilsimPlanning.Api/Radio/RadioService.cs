using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Radio;

public sealed record ChannelDto(string Id, string Label, decimal FrequencyMHz, bool NeedsLicense, bool LowPower);
public sealed record RegionDto(string Id, string Name, string Note);
public sealed record UnitOption(Guid Id, string Kind, string Name);

public sealed record NetDto(
    Guid Id,
    string Name,
    /// <summary><c>side</c>, <c>platoon</c> or <c>squad</c>.</summary>
    string UnitKind,
    Guid? UnitId,
    string UnitName,
    ChannelDto Primary,
    ChannelDto? Alternate,
    /// <summary><c>ok</c>, <c>conflict</c>, <c>license</c> or <c>notInRegion</c> (<see cref="RadioPlanner"/>).</summary>
    string Check);

public sealed record ConflictDto(string ChannelLabel, decimal FrequencyMHz, IReadOnlyList<string> Nets, bool Marshal);
public sealed record RadioLogEntry(DateTimeOffset At, string Who, string Text);

/// <summary>
/// CM2 for one reader. Staff get the region list, the units to pick from and the change log; leaders
/// see every net and the conflicts; a player sees the side-wide nets and their own unit's.
/// </summary>
public sealed record RadioView(
    string SideName,
    string ShortName,
    RegionDto Region,
    IReadOnlyList<RegionDto> Regions,
    IReadOnlyList<ChannelDto> Channels,
    ChannelDto? Marshal,
    IReadOnlyList<NetDto> Nets,
    IReadOnlyList<ConflictDto> Conflicts,
    bool CanEdit,
    IReadOnlyList<UnitOption> Units,
    IReadOnlyList<RadioLogEntry> Log);

public sealed record NetRequest(string? Name, Guid? PlatoonId, Guid? SquadId, string? PrimaryChannel, string? AlternateChannel);
public sealed record RadioSettingsRequest(string? Region, string? MarshalChannel);

/// <summary>
/// Radio nets (CM2, #1032, Q14). A new plan; the old FrequencyService, which took any frequency a
/// leader typed, is not carried over. Every channel comes from the region's legal list
/// (<see cref="RadioChannels"/>), checked on every write.
/// </summary>
public sealed class RadioService(AppDbContext db, IPlanAccess access, ICurrentUser me, IActivityLog activity, TimeProvider clock)
{
    public const int MaxNets = 50;

    public async Task<RadioView> ViewAsync(Guid planId, CancellationToken ct = default)
    {
        PlanRole role = await access.RequireAsync(planId, PlanRole.Player, ct);
        bool staff = PlanAccess.IsStaff(role);
        bool leader = role >= PlanRole.SquadLeader;

        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);
        RadioRegion region = RadioChannels.Region(plan.RadioRegion) ?? RadioChannels.Us;
        List<RadioNet> all = await db.RadioNets.AsNoTracking().Where(n => n.FactionPlanId == planId)
            .OrderBy(n => n.Order).ThenBy(n => n.CreatedAt).ToListAsync(ct);
        Dictionary<Guid, (string Kind, string Name, Guid? PlatoonId)> units = await UnitsAsync(planId, ct);

        List<NetChannels> shape = all.Select(Shape).ToList();
        IReadOnlyList<RadioConflict> conflicts = RadioPlanner.Conflicts(region, plan.MarshalChannel, shape);

        IEnumerable<RadioNet> visible = all;
        if (!leader)
        {
            /* A PLAYER SEES THE SIDE'S NETS AND THEIR OWN UNIT'S. The rest of the plan is the
             * leaders' to know; the board says "players see their own nets". */
            Guid accountId = me.AccountId;
            var row = await db.EventPlayers.AsNoTracking()
                .Where(p => p.FactionPlanId == planId && p.AccountId == accountId && p.Status == RosterStatus.OnTheSide)
                .Select(p => new { p.SquadId, p.PlatoonId })
                .FirstOrDefaultAsync(ct);
            Guid? squad = row?.SquadId;
            Guid? platoon = row?.PlatoonId ?? (squad is { } s && units.TryGetValue(s, out var u) ? u.PlatoonId : null);
            visible = all.Where(n => (n.PlatoonId is null && n.SquadId is null)
                                     || (n.SquadId is not null && n.SquadId == squad)
                                     || (n.PlatoonId is not null && n.PlatoonId == platoon));
        }

        List<NetDto> nets = visible.Select(n =>
        {
            (string kind, Guid? unitId, string unitName) = n.SquadId is { } sq && units.TryGetValue(sq, out var su) ? ("squad", (Guid?)sq, su.Name)
                : n.PlatoonId is { } pl && units.TryGetValue(pl, out var pu) ? ("platoon", (Guid?)pl, pu.Name)
                : ("side", (Guid?)null, $"{plan.ShortName ?? plan.SideName} command");
            return new NetDto(n.Id, n.Name, kind, unitId, unitName,
                Dto(RadioChannels.Find(region, n.PrimaryChannel)) ?? Unknown(n.PrimaryChannel),
                n.AlternateChannel is null ? null : Dto(RadioChannels.Find(region, n.AlternateChannel)) ?? Unknown(n.AlternateChannel),
                RadioPlanner.Check(region, Shape(n), conflicts));
        }).ToList();

        List<RadioLogEntry> log = [];
        if (staff)
            log = await db.PlanActivities.AsNoTracking()
                .Where(a => a.FactionPlanId == planId && a.Action.StartsWith("radio."))
                .OrderByDescending(a => a.At).Take(50)
                .Select(a => new RadioLogEntry(a.At,
                    db.Accounts.Where(x => x.Id == a.AccountId).Select(x => x.DisplayName ?? x.Email).FirstOrDefault() ?? "a leader",
                    a.Detail ?? a.Action))
                .ToListAsync(ct);

        return new RadioView(
            plan.SideName,
            plan.ShortName ?? plan.SideName,
            new RegionDto(region.Id, region.Name, region.Note),
            RadioChannels.Regions.Select(r => new RegionDto(r.Id, r.Name, r.Note)).ToList(),
            region.Channels.Select(c => Dto(c)!).ToList(),
            Dto(RadioChannels.Find(region, plan.MarshalChannel)),
            nets,
            // The conflicts name other units' nets, so only leaders get the list.
            leader ? conflicts.Select(c => new ConflictDto(c.ChannelLabel, c.FrequencyMHz, c.Nets, c.Marshal)).ToList() : [],
            staff,
            staff ? units.Select(kv => new UnitOption(kv.Key, kv.Value.Kind, kv.Value.Name)).ToList() : [],
            log);
    }

    public async Task<RadioView> AddNetAsync(Guid planId, NetRequest body, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == planId, ct);
        RadioRegion region = RadioChannels.Region(plan.RadioRegion) ?? RadioChannels.Us;

        int count = await db.RadioNets.CountAsync(n => n.FactionPlanId == planId, ct);
        if (count >= MaxNets)
            throw new ApiProblemException(409, "tooManyNets", $"A side can have at most {MaxNets} nets.");

        var net = new RadioNet { FactionPlanId = planId, Order = count + 1, CreatedAt = clock.GetUtcNow() };
        await ApplyAsync(planId, region, net, body, ct);
        db.RadioNets.Add(net);
        activity.Record(planId, "radio.netAdded", $"{net.Name} primary {Label(region, net.PrimaryChannel)}"
            + (net.AlternateChannel is null ? "" : $", alternate {Label(region, net.AlternateChannel)}"));
        await db.SaveChangesAsync(ct);
        return await ViewAsync(planId, ct);
    }

    public async Task<RadioView> UpdateNetAsync(Guid planId, Guid netId, NetRequest body, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == planId, ct);
        RadioRegion region = RadioChannels.Region(plan.RadioRegion) ?? RadioChannels.Us;
        RadioNet net = await db.RadioNets.FirstOrDefaultAsync(n => n.Id == netId && n.FactionPlanId == planId, ct)
            ?? throw Problems.NotFound("net");

        (string name, string primary, string? alternate) = (net.Name, net.PrimaryChannel, net.AlternateChannel);
        await ApplyAsync(planId, region, net, body, ct);

        /* THE CHANGE LOG SAYS WHAT MOVED, "Spear primary FRS 5 -> FRS 3", because the question it
         * answers is "who moved us onto Anvil's channel". */
        var changes = new List<string>();
        if (net.Name != name) changes.Add($"renamed {name} -> {net.Name}");
        if (net.PrimaryChannel != primary) changes.Add($"primary {Label(region, primary)} -> {Label(region, net.PrimaryChannel)}");
        if (net.AlternateChannel != alternate)
            changes.Add($"alternate {(alternate is null ? "none" : Label(region, alternate))} -> {(net.AlternateChannel is null ? "none" : Label(region, net.AlternateChannel))}");
        if (changes.Count > 0) activity.Record(planId, "radio.netChanged", $"{net.Name} {string.Join(", ", changes)}");

        await db.SaveChangesAsync(ct);
        return await ViewAsync(planId, ct);
    }

    public async Task<RadioView> RemoveNetAsync(Guid planId, Guid netId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        RadioNet net = await db.RadioNets.FirstOrDefaultAsync(n => n.Id == netId && n.FactionPlanId == planId, ct)
            ?? throw Problems.NotFound("net");
        db.RadioNets.Remove(net);
        activity.Record(planId, "radio.netRemoved", $"{net.Name} removed");
        await db.SaveChangesAsync(ct);
        return await ViewAsync(planId, ct);
    }

    /// <summary>
    /// The region and the event's marshal net. A region change is refused while any net uses a
    /// channel that is not legal in the new region: moving them is the leader's decision, and
    /// silently dropping a channel would leave a platoon with no net on game day.
    /// </summary>
    public async Task<RadioView> SettingsAsync(Guid planId, RadioSettingsRequest body, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == planId, ct);
        RadioRegion region = RadioChannels.Region(body.Region ?? plan.RadioRegion)
            ?? throw new ApiProblemException(400, "badRegion", "Choose a region: United States or Europe.");

        if (region.Id != plan.RadioRegion)
        {
            var rows = await db.RadioNets.Where(n => n.FactionPlanId == planId)
                .Select(n => new { n.Name, n.PrimaryChannel, n.AlternateChannel }).ToListAsync(ct);
            string[] outside = rows
                .Where(n => RadioChannels.Find(region, n.PrimaryChannel) is null
                            || (n.AlternateChannel is not null && RadioChannels.Find(region, n.AlternateChannel) is null))
                .Select(n => n.Name).ToArray();
            if (outside.Length > 0)
                throw new ApiProblemException(409, "netsOutsideRegion",
                    $"{string.Join(", ", outside)} {(outside.Length == 1 ? "uses a channel" : "use channels")} that {region.Name} does not allow. Move or remove {(outside.Length == 1 ? "it" : "them")} first.");
            activity.Record(planId, "radio.regionChanged", $"Region set to {region.Name}");
        }

        string? marshal = null;
        if (!string.IsNullOrWhiteSpace(body.MarshalChannel))
        {
            RadioChannel channel = RadioChannels.Find(region, body.MarshalChannel)
                ?? throw new ApiProblemException(400, "channelNotInRegion", $"That channel is not on the {region.Name} list.");
            marshal = channel.Id;
        }
        if (marshal != plan.MarshalChannel)
            activity.Record(planId, "radio.marshalSet",
                marshal is null ? "Cleared the event's marshal net" : $"Marked {Label(region, marshal)} as the event's marshal net");

        plan.RadioRegion = region.Id;
        plan.MarshalChannel = marshal;
        await db.SaveChangesAsync(ct);
        return await ViewAsync(planId, ct);
    }

    /// <summary>
    /// The whole radio plan at once, for an AI assistant (MCP <c>set_radio_plan</c>, #1033): the region,
    /// the event's marshal net, and the full list of nets, which replaces the current one.
    ///
    /// <para><b>ALL OR NOTHING.</b> Every net is checked with the same rules as the editor before
    /// anything is written, so one illegal channel leaves the plan exactly as it was rather than half
    /// replaced. <paramref name="nets"/> null means "leave the nets alone".</para>
    /// </summary>
    public async Task<RadioView> ReplaceAsync(Guid planId, RadioSettingsRequest settings, IReadOnlyList<NetRequest>? nets, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == planId, ct);
        RadioRegion region = RadioChannels.Region(settings.Region ?? plan.RadioRegion)
            ?? throw new ApiProblemException(400, "badRegion", "Choose a region: United States or Europe.");

        string? marshal = null;
        if (!string.IsNullOrWhiteSpace(settings.MarshalChannel))
            marshal = (RadioChannels.Find(region, settings.MarshalChannel)
                ?? throw new ApiProblemException(400, "channelNotInRegion", $"The marshal channel is not on the {region.Name} list.")).Id;

        if (nets is null)
        {
            if (region.Id != plan.RadioRegion) return await SettingsAsync(planId, settings, ct);
        }
        else
        {
            if (nets.Count > MaxNets)
                throw new ApiProblemException(409, "tooManyNets", $"A side can have at most {MaxNets} nets.");
            DateTimeOffset now = clock.GetUtcNow();
            var built = new List<RadioNet>();
            for (int i = 0; i < nets.Count; i++)
            {
                var net = new RadioNet { FactionPlanId = planId, Order = i + 1, CreatedAt = now };
                await ApplyAsync(planId, region, net, nets[i], ct);   // throws before anything is written
                built.Add(net);
            }
            db.RadioNets.RemoveRange(await db.RadioNets.Where(n => n.FactionPlanId == planId).ToListAsync(ct));
            db.RadioNets.AddRange(built);
            if (region.Id != plan.RadioRegion) activity.Record(planId, "radio.regionChanged", $"Region set to {region.Name}");
            activity.Record(planId, "radio.planReplaced",
                $"Set {built.Count} nets: {string.Join(", ", built.Select(n => $"{n.Name} {Label(region, n.PrimaryChannel)}"))}");
            plan.RadioRegion = region.Id;
        }

        if (marshal != plan.MarshalChannel)
            activity.Record(planId, "radio.marshalSet",
                marshal is null ? "Cleared the event's marshal net" : $"Marked {Label(region, marshal)} as the event's marshal net");
        plan.MarshalChannel = marshal;
        await db.SaveChangesAsync(ct);
        return await ViewAsync(planId, ct);
    }

    /// <summary>The CHIRP CSV of the nets this reader can see.</summary>
    public async Task<string> ChirpAsync(Guid planId, CancellationToken ct = default)
    {
        RadioView view = await ViewAsync(planId, ct);
        RadioRegion region = RadioChannels.Region(view.Region.Id) ?? RadioChannels.Us;
        return RadioPlanner.ChirpCsv(region, view.Nets.Select(n => new NetChannels(n.Id, n.Name, n.Primary.Id, n.Alternate?.Id)));
    }

    private async Task ApplyAsync(Guid planId, RadioRegion region, RadioNet net, NetRequest body, CancellationToken ct)
    {
        string name = Problems.Required(body.Name, "name", "a net name", 32);

        if (body.PlatoonId is not null && body.SquadId is not null)
            throw new ApiProblemException(400, "oneUnit", "A net belongs to the side, one platoon, or one squad.");
        if (body.PlatoonId is { } platoonId
            && !await db.Platoons.AnyAsync(p => p.Id == platoonId && p.FactionPlanId == planId, ct))
            throw Problems.NotFound("platoon");
        if (body.SquadId is { } squadId
            && !await db.Squads.AnyAsync(s => s.Id == squadId && s.Platoon.FactionPlanId == planId, ct))
            throw Problems.NotFound("squad");

        /* ONLY A LEGAL CHANNEL IS SAVED (Q14). The page offers only the region's list; this is the
         * check that holds for a script, an old tab, or an assistant. */
        RadioChannel primary = RadioChannels.Find(region, body.PrimaryChannel)
            ?? throw new ApiProblemException(400, "channelNotInRegion", $"Choose a primary channel from the {region.Name} list.");
        RadioChannel? alternate = null;
        if (!string.IsNullOrWhiteSpace(body.AlternateChannel))
        {
            alternate = RadioChannels.Find(region, body.AlternateChannel)
                ?? throw new ApiProblemException(400, "channelNotInRegion", $"Choose an alternate channel from the {region.Name} list.");
            if (alternate.FrequencyMHz == primary.FrequencyMHz)
                throw new ApiProblemException(400, "alternateSameAsPrimary", "The alternate is the same frequency as the primary.");
        }

        net.Name = name;
        net.PlatoonId = body.PlatoonId;
        net.SquadId = body.SquadId;
        net.PrimaryChannel = primary.Id;
        net.AlternateChannel = alternate?.Id;
    }

    private async Task<Dictionary<Guid, (string Kind, string Name, Guid? PlatoonId)>> UnitsAsync(Guid planId, CancellationToken ct)
    {
        var platoons = await db.Platoons.AsNoTracking().Where(p => p.FactionPlanId == planId).OrderBy(p => p.Order)
            .Select(p => new { p.Id, p.Name }).ToListAsync(ct);
        var squads = await db.Squads.AsNoTracking().Where(s => s.Platoon.FactionPlanId == planId)
            .OrderBy(s => s.Platoon.Order).ThenBy(s => s.Order)
            .Select(s => new { s.Id, s.Name, s.PlatoonId }).ToListAsync(ct);
        var units = new Dictionary<Guid, (string, string, Guid?)>();
        foreach (var p in platoons) units[p.Id] = ("platoon", p.Name, null);
        foreach (var s in squads) units[s.Id] = ("squad", s.Name, s.PlatoonId);
        return units;
    }

    /// <summary>
    /// The side's radio conflicts, for the send check (G01). The same planner as the Radio page, so the check
    /// and the page cannot name different conflicts. It checks no access: the caller has done that.
    /// </summary>
    public async Task<IReadOnlyList<RadioConflict>> ConflictsForAsync(Guid planId, CancellationToken ct = default)
    {
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);
        RadioRegion region = RadioChannels.Region(plan.RadioRegion) ?? RadioChannels.Us;
        List<RadioNet> nets = await db.RadioNets.AsNoTracking().Where(n => n.FactionPlanId == planId).ToListAsync(ct);
        return RadioPlanner.Conflicts(region, plan.MarshalChannel, nets.Select(Shape).ToList());
    }

    private static NetChannels Shape(RadioNet n) => new(n.Id, n.Name, n.PrimaryChannel, n.AlternateChannel);
    private static ChannelDto? Dto(RadioChannel? c) => c is null ? null : new(c.Id, c.Label, c.FrequencyMHz, c.NeedsLicense, c.LowPower);
    private static ChannelDto Unknown(string id) => new(id, id, 0m, false, false);
    private static string Label(RadioRegion region, string id) => RadioChannels.Find(region, id)?.Label ?? id;
}
