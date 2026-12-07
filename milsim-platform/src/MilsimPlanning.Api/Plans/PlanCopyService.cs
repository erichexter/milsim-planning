using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;

namespace MilsimPlanning.Api.Plans;

/// <summary>A plan the caller led, as C06's "Copy from" list shows it, with what each part would bring.</summary>
public sealed record CopySource(
    Guid Id, string SideName, string ShortName, string EventName, DateOnly? StartsOn, DateOnly? EndsOn,
    int Players, int Platoons, int Squads, int Sections, int Nets);

/// <summary>C06's choices. Players, change requests and unit leaders are never copied, whatever is sent.</summary>
public sealed record CopyFromRequest(Guid SourcePlanId, bool Units, bool Briefing, bool RadioNets);

public sealed record CopyResult(int Platoons, int Squads, int Sections, int Nets);

/// <summary>
/// Copy from a past plan (C06, #1039): start a new side's plan from one the leader ran before.
///
/// <para><b>THE PEOPLE STAY BEHIND.</b> Players, places to claim, unit leaders and change requests are
/// never copied: each is a person who said yes to ONE event, and copying them would put people on a
/// side they never joined. C06 says so, and points the leader at Recruiting to ask them again.</para>
///
/// <para><b>INTO A PLAN THE CALLER JUST MADE.</b> The wizard makes the plan in step 2, so the caller is
/// its owner; this copies parts into it. The caller must be staff on both plans: a co-leader of the
/// source cannot copy it into somebody else's plan, and nobody can copy a plan they do not lead.</para>
///
/// <para>Briefing sections come over as text only. An attachment is a file stored under the source
/// plan, and pointing the copy at it would tie two plans to one file that either could delete.</para>
/// </summary>
public sealed class PlanCopyService(AppDbContext db, ICurrentUser me, IPlanAccess access, IActivityLog activity, TimeProvider clock)
{
    /// <summary>The plans this account leads or helps lead, newest first, for the "Copy from" list.</summary>
    public async Task<IReadOnlyList<CopySource>> SourcesAsync(Guid? excludePlanId, CancellationToken ct = default)
    {
        Guid accountId = me.AccountId;
        return await db.FactionStaff
            .Where(s => s.AccountId == accountId && s.FactionPlanId != excludePlanId)
            .Select(s => s.FactionPlan)
            .OrderByDescending(p => p.StartsOn).ThenByDescending(p => p.CreatedAt)
            .Select(p => new CopySource(
                p.Id, p.SideName, p.ShortName ?? p.SideName, p.EventName, p.StartsOn, p.EndsOn,
                p.Players.Count(x => x.Status == RosterStatus.OnTheSide),
                p.Platoons.Count,
                p.Platoons.SelectMany(x => x.Squads).Count(),
                p.InfoSections.Count,
                p.RadioNets.Count))
            .ToListAsync(ct);
    }

    public async Task<CopyResult> CopyAsync(Guid targetPlanId, CopyFromRequest body, CancellationToken ct = default)
    {
        await access.RequireAsync(targetPlanId, PlanRole.CoLeader, ct);
        if (body.SourcePlanId == targetPlanId)
            throw Problems.Invalid("samePlan", "Choose a different plan to copy from.");
        await access.RequireAsync(body.SourcePlanId, PlanRole.CoLeader, ct);

        FactionPlan source = await db.FactionPlans.AsNoTracking()
            .Include(p => p.Platoons).ThenInclude(p => p.Squads)
            .Include(p => p.InfoSections)
            .Include(p => p.RadioNets)
            .FirstAsync(p => p.Id == body.SourcePlanId, ct);
        FactionPlan target = await db.FactionPlans.FirstAsync(p => p.Id == targetPlanId, ct);

        var platoonMap = new Dictionary<Guid, Platoon>();
        var squadMap = new Dictionary<Guid, Squad>();
        int squads = 0, sections = 0, nets = 0;

        if (body.Units)
        {
            /* Into an empty plan only: copying units twice would give a side two "1st Platoon"s, and
             * a leader who already built units is better asked than silently merged. */
            if (await db.Platoons.AnyAsync(p => p.FactionPlanId == targetPlanId, ct))
                throw new ApiProblemException(409, "unitsExist", "This plan already has platoons. Copy units only into a plan with none.");
            foreach (Platoon p in source.Platoons.OrderBy(p => p.Order))
            {
                var copy = new Platoon { Id = Guid.NewGuid(), FactionPlanId = targetPlanId, Name = p.Name, Order = p.Order, IsCommandElement = p.IsCommandElement };
                platoonMap[p.Id] = copy;
                db.Platoons.Add(copy);
                foreach (Squad s in p.Squads.OrderBy(s => s.Order))
                {
                    var sq = new Squad { Id = Guid.NewGuid(), Platoon = copy, Name = s.Name, Order = s.Order };
                    squadMap[s.Id] = sq;
                    db.Squads.Add(sq);
                    squads++;
                }
            }
        }

        if (body.Briefing)
        {
            int start = await db.InfoSections.Where(s => s.FactionPlanId == targetPlanId).Select(s => (int?)s.Order).MaxAsync(ct) ?? 0;
            foreach (InfoSection s in source.InfoSections.OrderBy(s => s.Order))
            {
                /* A copied section is a DRAFT: last event's briefing must not appear to this event's players the
                 * moment it is copied. The audience and the Tracking flag come with it. */
                db.InfoSections.Add(new InfoSection
                {
                    FactionPlanId = targetPlanId, Title = s.Title, BodyMarkdown = s.BodyMarkdown, Order = start + s.Order,
                    Audience = s.Audience, InTracking = s.InTracking,
                });
                sections++;
            }
        }

        if (body.RadioNets)
        {
            if (await db.RadioNets.AnyAsync(n => n.FactionPlanId == targetPlanId, ct))
                throw new ApiProblemException(409, "netsExist", "This plan already has radio nets. Copy nets only into a plan with none.");

            /* The region comes with the nets, because a channel is only legal in its own region. The
             * marshal net does not: it belongs to the event, and the new event may use another. A net
             * keeps its unit only when the units came over too; otherwise it belongs to the side. */
            target.RadioRegion = source.RadioRegion;
            DateTimeOffset now = clock.GetUtcNow();
            foreach (RadioNet n in source.RadioNets.OrderBy(n => n.Order))
            {
                db.RadioNets.Add(new RadioNet
                {
                    FactionPlanId = targetPlanId,
                    Name = n.Name,
                    PrimaryChannel = n.PrimaryChannel,
                    AlternateChannel = n.AlternateChannel,
                    Order = n.Order,
                    CreatedAt = now,
                    PlatoonId = n.PlatoonId is { } pid && platoonMap.TryGetValue(pid, out Platoon? pl) ? pl.Id : null,
                    SquadId = n.SquadId is { } sid && squadMap.TryGetValue(sid, out Squad? sq) ? sq.Id : null,
                });
                nets++;
            }
        }

        var parts = new List<string>();
        if (body.Units) parts.Add($"{platoonMap.Count} platoons, {squads} squads");
        if (body.Briefing) parts.Add($"{sections} briefing sections");
        if (body.RadioNets) parts.Add($"{nets} radio nets");
        if (parts.Count == 0) throw Problems.Invalid("nothingChosen", "Choose at least one thing to copy.");
        activity.Record(targetPlanId, "plan.copiedFrom", $"{string.Join(", ", parts)} from {source.ShortName ?? source.SideName} · {source.EventName}");
        target.UpdatedAt = clock.GetUtcNow();

        await db.SaveChangesAsync(ct);
        return new CopyResult(platoonMap.Count, squads, sections, nets);
    }
}
