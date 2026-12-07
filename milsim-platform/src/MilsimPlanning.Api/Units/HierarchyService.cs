using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Notifications;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Units;

/// <summary>
/// The unit builder: platoons, squads and who is in them (old HierarchyService, HIER-01..06). Every
/// method asks <see cref="IPlanAccess"/> first, and every child (platoon, squad, player) is looked up
/// inside the plan named by the route, so an id from another plan is "not found" even for someone who
/// leads both. The copied AssertCommanderAccess (owner only, so co-leaders could not build units) is gone.
/// </summary>
public sealed class HierarchyService(AppDbContext db, IPlanAccess access, ICurrentUser me, IActivityLog activity, INotificationQueue notifications)
{
    public async Task<PlatoonCreated> CreatePlatoonAsync(Guid planId, CreatePlatoonRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        string name = Problems.Required(request.Name, "name", "a platoon name", UnitLimits.MaxName);

        int maxOrder = await db.Platoons.Where(p => p.FactionPlanId == planId).MaxAsync(p => (int?)p.Order, ct) ?? 0;
        var platoon = new Platoon { FactionPlanId = planId, Name = name, Order = maxOrder + 1, IsCommandElement = request.IsCommandElement };
        db.Platoons.Add(platoon);
        activity.Record(planId, "platoon.created", name);
        await db.SaveChangesAsync(ct);
        return new PlatoonCreated(platoon.Id, platoon.Name, platoon.IsCommandElement);
    }

    /// <summary>Rename a platoon (H01). The Tracking label cap is checked here.</summary>
    public async Task RenamePlatoonAsync(Guid planId, Guid platoonId, RenameUnitRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        string name = Problems.Required(request.Name, "name", "a platoon name", UnitLimits.MaxName);
        Platoon platoon = await PlatoonAsync(planId, platoonId, ct);
        platoon.Name = name;
        activity.Record(planId, "platoon.renamed", name);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Delete a platoon and its squads (H01). The players in it are not deleted: the database sets their
    /// platoon and squad to null, so they return to "Not assigned" rather than vanish.
    /// </summary>
    public async Task DeletePlatoonAsync(Guid planId, Guid platoonId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        Platoon platoon = await PlatoonAsync(planId, platoonId, ct);
        db.Platoons.Remove(platoon);
        activity.Record(planId, "platoon.deleted", platoon.Name);
        await db.SaveChangesAsync(ct);
    }

    public async Task<SquadCreated> CreateSquadAsync(Guid planId, Guid platoonId, CreateSquadRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        string name = Problems.Required(request.Name, "name", "a squad name", UnitLimits.MaxName);
        Platoon platoon = await db.Platoons.FirstOrDefaultAsync(p => p.Id == platoonId && p.FactionPlanId == planId, ct)
            ?? throw Problems.NotFound("platoon");

        int maxOrder = await db.Squads.Where(s => s.PlatoonId == platoonId).MaxAsync(s => (int?)s.Order, ct) ?? 0;
        var squad = new Squad { PlatoonId = platoonId, Name = name, Order = maxOrder + 1 };
        db.Squads.Add(squad);
        activity.Record(planId, "squad.created", $"{name} in {platoon.Name}");
        await db.SaveChangesAsync(ct);
        return new SquadCreated(squad.Id, platoonId, squad.Name);
    }

    /// <summary>Rename a squad (H01). The Tracking label cap is checked here.</summary>
    public async Task RenameSquadAsync(Guid planId, Guid squadId, RenameUnitRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        string name = Problems.Required(request.Name, "name", "a squad name", UnitLimits.MaxName);
        Squad squad = await SquadAsync(planId, squadId, ct);
        squad.Name = name;
        activity.Record(planId, "squad.renamed", name);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Delete a squad (H01). Its players are not deleted: the database sets their squad to null, so they
    /// stay on the side and return to their platoon's unassigned players.
    /// </summary>
    public async Task DeleteSquadAsync(Guid planId, Guid squadId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        Squad squad = await SquadAsync(planId, squadId, ct);
        db.Squads.Remove(squad);
        activity.Record(planId, "squad.deleted", squad.Name);
        await db.SaveChangesAsync(ct);
    }

    public async Task SetPlayerRoleAsync(Guid planId, Guid playerId, SetPlayerRoleRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        EventPlayer player = await PlayerAsync(planId, playerId, ct);
        player.Role = Problems.Optional(request.Role, "role", 60);
        activity.Record(planId, "player.roleSet", $"{player.Name}: {player.Role ?? "(none)"}");
        await db.SaveChangesAsync(ct);
    }

    /// <summary>HIER-03..05: put a player in a squad (and so its platoon), or unassign with null.</summary>
    public async Task AssignSquadAsync(Guid planId, Guid playerId, Guid? squadId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        EventPlayer player = await PlayerAsync(planId, playerId, ct);
        Squad? squad = squadId is { } id ? await SquadAsync(planId, id, ct) : null;
        SquadChangeJob? job = await MoveToSquadAsync(planId, player, squad, ct);
        activity.Record(planId, "player.assigned", $"{player.Name} → {Describe(squad)}");
        await db.SaveChangesAsync(ct);
        if (job is not null) await notifications.EnqueueAsync(job, ct);
    }

    /// <summary>
    /// What a single move would do, without doing it (#1251, M5): the names, and whether the "your squad
    /// changed" email would go. It uses the same test as <see cref="MoveToSquadAsync"/>, so the preview
    /// and the move cannot disagree. A move to a platoon HQ never emails.
    /// </summary>
    public async Task<MovePreview> PreviewMoveAsync(Guid planId, Guid playerId, Guid? squadId, Guid? platoonId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        EventPlayer player = await PlayerAsync(planId, playerId, ct);
        Squad? from = player.SquadId is { } oldId ? await SquadAsync(planId, oldId, ct) : null;
        Squad? squad = squadId is { } sid ? await SquadAsync(planId, sid, ct) : null;
        Platoon? platoon = platoonId is { } pid ? await PlatoonAsync(planId, pid, ct) : null;

        bool squadMove = platoon is null;
        bool changes = !(player.SquadId == squad?.Id && (squad is not null || player.PlatoonId is null));
        bool bound = player.AccountId is not null && player.Email is not null;
        return new MovePreview(player.Name, Describe(from), platoon is null ? Describe(squad) : $"{platoon.Name} HQ", squadMove && changes && bound);
    }

    /// <summary>The platoon's HQ slot (command element): sets the platoon and clears the squad.</summary>
    public async Task AssignToPlatoonAsync(Guid planId, Guid playerId, Guid? platoonId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        EventPlayer player = await PlayerAsync(planId, playerId, ct);
        Platoon? platoon = platoonId is { } id ? await PlatoonAsync(planId, id, ct) : null;
        player.PlatoonId = platoon?.Id;
        player.SquadId = null;
        activity.Record(planId, "player.assigned", $"{player.Name} → {platoon?.Name ?? "(unassigned)"} HQ");
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Moves several players at once. All of them must be on this plan's roster, and the destination must be
    /// a unit of this plan; otherwise nothing moves.
    /// </summary>
    public async Task<int> BulkAssignAsync(Guid planId, BulkAssignRequest request, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        List<Guid> ids = (request.PlayerIds ?? []).Distinct().ToList();
        if (ids.Count == 0) throw Problems.Invalid("noPlayers", "Choose at least one player.");
        if (ids.Count > RosterLimit) throw Problems.Invalid("tooManyPlayers", $"At most {RosterLimit} players at once.");

        string destination = request.Destination ?? "";
        Squad? squad = null;
        Platoon? platoon = null;
        if (destination.StartsWith("squad:", StringComparison.Ordinal) && Guid.TryParse(destination["squad:".Length..], out Guid sid))
            squad = await SquadAsync(planId, sid, ct);
        else if (destination.StartsWith("platoon:", StringComparison.Ordinal) && Guid.TryParse(destination["platoon:".Length..], out Guid pid))
            platoon = await PlatoonAsync(planId, pid, ct);
        else
            throw Problems.Invalid("badDestination", "The destination must be squad:{id} or platoon:{id}.");

        List<EventPlayer> players = await db.EventPlayers
            .Include(p => p.Squad).ThenInclude(s => s!.Platoon)
            .Where(p => p.FactionPlanId == planId && ids.Contains(p.Id))
            .ToListAsync(ct);
        if (players.Count != ids.Count) throw Problems.NotFound("player");

        var jobs = new List<SquadChangeJob>();
        foreach (EventPlayer player in players)
        {
            if (squad is not null)
            {
                if (await MoveToSquadAsync(planId, player, squad, ct) is { } job) jobs.Add(job);
            }
            else
            {
                player.PlatoonId = platoon!.Id;
                player.SquadId = null;
            }
        }

        activity.Record(planId, "players.bulkAssigned", $"{players.Count} → {(squad is not null ? Describe(squad) : platoon!.Name + " HQ")}");
        await db.SaveChangesAsync(ct);
        foreach (SquadChangeJob job in jobs) await notifications.EnqueueAsync(job, ct);
        return players.Count;
    }

    /// <summary>
    /// Set the whole unit structure at once (#1022, the assistant's <c>set_units</c>). The list is the
    /// side's platoons and squads in order: a unit with an id is kept and renamed, a unit with no id is
    /// made, and a unit left out is deleted. Players in a deleted unit are not deleted; the database
    /// returns them to "Not assigned". Nothing changes if any name is refused or any id is not on the side.
    /// </summary>
    public async Task<RosterHierarchyDto> SetUnitsAsync(Guid planId, IReadOnlyList<SetUnitsPlatoon> platoons, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        platoons ??= [];

        // Validate every name BEFORE any change, so a bad one anywhere leaves the side untouched.
        foreach (SetUnitsPlatoon p in platoons)
        {
            Problems.Required(p.Name, "name", "a platoon name", UnitLimits.MaxName);
            foreach (SetUnitsSquad s in p.Squads ?? []) Problems.Required(s.Name, "name", "a squad name", UnitLimits.MaxName);
        }

        List<Platoon> existing = await db.Platoons
            .Include(p => p.Squads)
            .Where(p => p.FactionPlanId == planId)
            .ToListAsync(ct);

        // Every id the caller names must already be on THIS side, or the whole call is refused.
        var existingPlatoons = existing.ToDictionary(p => p.Id);
        var existingSquads = existing.SelectMany(p => p.Squads).ToDictionary(s => s.Id);
        foreach (SetUnitsPlatoon p in platoons)
        {
            if (p.Id is { } pid && !existingPlatoons.ContainsKey(pid)) throw Problems.NotFound("platoon");
            foreach (SetUnitsSquad s in p.Squads ?? [])
                if (s.Id is { } sid && !existingSquads.ContainsKey(sid)) throw Problems.NotFound("squad");
        }

        // Delete platoons the caller left out. The cascade removes their squads and frees their players.
        var keptPlatoonIds = platoons.Where(p => p.Id is not null).Select(p => p.Id!.Value).ToHashSet();
        foreach (Platoon p in existing.Where(p => !keptPlatoonIds.Contains(p.Id)))
            db.Platoons.Remove(p);

        int order = 0;
        foreach (SetUnitsPlatoon p in platoons)
        {
            string name = p.Name!.Trim();
            Platoon platoon;
            if (p.Id is { } pid)
            {
                platoon = existingPlatoons[pid];
                platoon.Name = name;
                platoon.IsCommandElement = p.IsCommandElement;
                platoon.Order = ++order;
            }
            else
            {
                platoon = new Platoon { FactionPlanId = planId, Name = name, IsCommandElement = p.IsCommandElement, Order = ++order };
                db.Platoons.Add(platoon);
            }

            List<SetUnitsSquad> squads = p.Squads ?? [];
            var keptSquadIds = squads.Where(s => s.Id is not null).Select(s => s.Id!.Value).ToHashSet();
            // Delete squads the caller left out of this platoon.
            foreach (Squad s in platoon.Squads.Where(s => !keptSquadIds.Contains(s.Id)).ToList())
                db.Squads.Remove(s);

            int squadOrder = 0;
            foreach (SetUnitsSquad s in squads)
            {
                string squadName = s.Name!.Trim();
                if (s.Id is { } sid)
                {
                    Squad squad = existingSquads[sid];
                    /* A squad id from a DIFFERENT platoon is still refused: moving a squad between
                     * platoons is not what "set" means, and it would strand the squad's players. */
                    if (squad.PlatoonId != platoon.Id) throw Problems.NotFound("squad");
                    squad.Name = squadName;
                    squad.Order = ++squadOrder;
                }
                else
                {
                    db.Squads.Add(new Squad { Platoon = platoon, Name = squadName, Order = ++squadOrder });
                }
            }
        }

        activity.Record(planId, "units.set", $"{platoons.Count} platoons");
        await db.SaveChangesAsync(ct);
        return await GetRosterHierarchyAsync(planId, ct);
    }

    /// <summary>HIER-06: the side's units and who is in them. Anyone on the side may look.</summary>
    public async Task<RosterHierarchyDto> GetRosterHierarchyAsync(Guid planId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.Player, ct);

        List<Platoon> platoons = await db.Platoons
            .AsNoTracking()
            .Where(p => p.FactionPlanId == planId)
            .Include(p => p.Squads)
            .OrderBy(p => p.Order)
            .ToListAsync(ct);
        List<EventPlayer> players = await db.EventPlayers
            .AsNoTracking()
            .Where(p => p.FactionPlanId == planId)
            .OrderBy(p => p.Name)
            .ToListAsync(ct);

        static PlayerDto Dto(EventPlayer p) => new(p.Id, p.Name, p.Callsign, p.TeamAffiliation, p.Role);

        List<PlatoonDto> platoonDtos = platoons.Select(p => new PlatoonDto(
            p.Id,
            p.Name,
            p.IsCommandElement,
            players.Where(ep => ep.PlatoonId == p.Id && ep.SquadId is null).Select(Dto).ToList(),
            p.Squads.OrderBy(s => s.Order).Select(s => new SquadDto(
                s.Id, s.Name, players.Where(ep => ep.SquadId == s.Id).Select(Dto).ToList())).ToList()
        )).ToList();

        List<PlayerDto> unassigned = players.Where(ep => ep.SquadId is null && ep.PlatoonId is null).Select(Dto).ToList();
        return new RosterHierarchyDto(platoonDtos, unassigned);
    }

    /// <summary>The caller's own roster row: their platoon, squad and callsign. Never anyone else's.</summary>
    public async Task<MyAssignmentDto> GetMyAssignmentAsync(Guid planId, CancellationToken ct = default)
    {
        await access.RequireAsync(planId, PlanRole.Player, ct);
        Guid accountId = me.AccountId;
        EventPlayer player = await db.EventPlayers
            .AsNoTracking()
            .Include(p => p.Squad)
            .Include(p => p.Platoon)
            .FirstOrDefaultAsync(p => p.FactionPlanId == planId && p.AccountId == accountId, ct)
            ?? throw Problems.NotOnRoster();

        return new MyAssignmentDto(
            player.Id, player.Name, player.Callsign, player.TeamAffiliation, player.Role,
            player.Platoon is null ? null : new UnitRef(player.Platoon.Id, player.Platoon.Name),
            player.Squad is null ? null : new UnitRef(player.Squad.Id, player.Squad.Name),
            player.SquadId is not null || player.PlatoonId is not null);
    }

    private const int RosterLimit = 5000;

    /// <summary>
    /// Sets the squad and its platoon. Returns the "your squad changed" email for a player whose account is
    /// bound (they confirmed this email), or null when there is nobody to tell or nothing changed.
    /// </summary>
    private async Task<SquadChangeJob?> MoveToSquadAsync(Guid planId, EventPlayer player, Squad? squad, CancellationToken ct)
    {
        if (player.SquadId == squad?.Id && (squad is not null || player.PlatoonId is null)) return null;

        Squad? old = player.SquadId is { } oldId
            ? await db.Squads.AsNoTracking().Include(s => s.Platoon).FirstOrDefaultAsync(s => s.Id == oldId, ct)
            : null;
        player.SquadId = squad?.Id;
        player.PlatoonId = squad?.PlatoonId;

        /* A leader moves unclaimed places between squads all the time: that is how a side is built
         * before anybody signs in. What cannot happen is TELLING them about it, so the move is
         * allowed and only the email is skipped (#1000). */
        if (player.AccountId is null || player.Email is null) return null;
        string side = await db.FactionPlans.Where(p => p.Id == planId).Select(p => p.SideName).FirstAsync(ct);
        return new SquadChangeJob(
            player.Email, player.Name, side,
            old?.Platoon.Name ?? "(unassigned)", old?.Name ?? "(unassigned)",
            squad?.Platoon.Name ?? "(unassigned)", squad?.Name ?? "(unassigned)");
    }

    private async Task<EventPlayer> PlayerAsync(Guid planId, Guid playerId, CancellationToken ct) =>
        await db.EventPlayers.FirstOrDefaultAsync(p => p.Id == playerId && p.FactionPlanId == planId, ct)
        ?? throw Problems.NotFound("player");

    private async Task<Squad> SquadAsync(Guid planId, Guid squadId, CancellationToken ct) =>
        await db.Squads.Include(s => s.Platoon).FirstOrDefaultAsync(s => s.Id == squadId && s.Platoon.FactionPlanId == planId, ct)
        ?? throw Problems.NotFound("squad");

    private async Task<Platoon> PlatoonAsync(Guid planId, Guid platoonId, CancellationToken ct) =>
        await db.Platoons.FirstOrDefaultAsync(p => p.Id == platoonId && p.FactionPlanId == planId, ct)
        ?? throw Problems.NotFound("platoon");

    private static string Describe(Squad? squad) => squad is null ? "(unassigned)" : $"{squad.Name}, {squad.Platoon.Name}";
}

/// <summary>A move, described before it happens. <see cref="WillEmail"/> is true when the player is told by email.</summary>
public sealed record MovePreview(string Player, string From, string To, bool WillEmail);
