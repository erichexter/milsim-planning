using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Send;

namespace MilsimPlanning.Api.Controllers;

/// <summary>
/// Development only: puts Raven's side in the state the screenshot harness needs for G03 and G05 (#1207),
/// "sent to Tracking, and it is game day", then takes it out again. The dev stack has no real Tracking game,
/// so the harness cannot get there by sending. This writes a finished send job and a sealed sender token
/// that point at the fake Tracking's game (<c>tools/fake-tracking</c>, event <see cref="EventId"/>).
/// <para><b>WHY A SEPARATE ROUTE AND NOT THE SEED:</b> a seeded send would change every other board on Raven
/// (G01 would read "already sent"). A route lets one board set the state up and remove it again.</para>
/// Answers 404 unless the app runs in Development with <c>Dev:Seed=true</c>. It is never reachable in
/// Production: the environment check is the first line of each action.
/// </summary>
[ApiController]
[Route("api/dev/game-day")]
[AllowAnonymous]
public sealed class DevGameDayController(
    IWebHostEnvironment env, IConfiguration config, AppDbContext db, SenderTokenProtector protector, TimeProvider clock) : ControllerBase
{
    /// <summary>The id the fake Tracking answers for. Kept in step with tools/fake-tracking/server.mjs.</summary>
    public static readonly Guid EventId = Guid.Parse("e5e5e5e5-0000-4000-8000-00000000a105");

    /// <summary>A token the fake Tracking already knows (it is Baron's "Claude (dev)" token there).</summary>
    private const string FakeToken = "bft_dev_baron_claude";

    private static DateOnly? _startsOnBefore;
    private static bool _saved;

    private bool Allowed => env.IsDevelopment() && config.GetValue<bool>("Dev:Seed");

    [HttpPost]
    public async Task<IActionResult> Seed([FromQuery] string? state, CancellationToken ct)
    {
        if (!Allowed) return NotFound();
        if (state is not (null or "" or "gameDay" or "changes" or "hold" or "ready")) return BadRequest("state is gameDay, changes, hold or ready");
        FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == DevSeed.RavenPlan, ct);
        await Clear(plan.Id, ct);

        if (!_saved) { _startsOnBefore = plan.StartsOn; _saved = true; }
        if (state == "ready") return await SeedReady(plan, ct);
        if (state == "changes") return await SeedChanges(plan, ct);
        if (state == "hold") return await SeedHold(plan, ct);
        TimeZoneInfo zone = plan.TimeZone is { Length: > 0 } id && TimeZoneInfo.TryFindSystemTimeZoneById(id, out TimeZoneInfo? z) ? z : TimeZoneInfo.Utc;
        plan.StartsOn = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime);

        DateTimeOffset now = clock.GetUtcNow();
        var job = new SendJob
        {
            FactionPlanId = plan.Id, SenderAccountId = DevSeed.Baron, State = SendJobState.Done,
            TrackingEventId = EventId, CreatedAt = now.AddHours(-2), FinishedAt = now.AddHours(-2),
        };
        db.SendJobs.Add(job);
        db.SenderTokens.Add(new SenderToken
        {
            FactionPlanId = plan.Id, AccountId = DevSeed.Baron, TrackingTokenId = Guid.NewGuid(), Name = "BLUFOR Planning: dev", Hint = "laude",
            Cipher = protector.Seal(plan.Id, DevSeed.Baron, new TrackingToken(FakeToken)), CreatedAt = now.AddHours(-2),
        });
        await db.SaveChangesAsync(ct);
        return Ok(new { planId = plan.Id });
    }

    /// <summary>
    /// G06 (#1064 to #1066): a send that finished before it is game day, whose saved record differs from the plan
    /// as it is now in the ways the board shows: a move, a role change, an add, a removal, a moved start, a new AO
    /// and a unit rename. Built by taking the plan as it is and changing the record, so the list is real.
    /// </summary>
    private async Task<IActionResult> SeedChanges(FactionPlan plan, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        string email = (await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == DevSeed.Baron, ct)).Email;
        SentState sent = await SentState.BuildAsync(db, plan, email, ct);
        List<SentPlayer> players = [.. sent.Players];
        if (players.Count >= 4)
        {
            SentPlayer other = players.First(p => p.UnitId != players[0].UnitId);
            players[0] = players[0] with { UnitId = other.UnitId, Unit = other.Unit };   // moved
            players[1] = players[1] with { Role = players[1].Role == "Squad leader" ? "Rifleman" : "Squad leader" };   // role change
            players.RemoveAt(2);                                                          // add (not sent yet)
            players.Add(new SentPlayer("gone.dev@example.test", "GONE", players[0].Unit, players[0].UnitId, "Rifleman"));   // removal
        }
        List<SentUnit> units = [.. sent.Units];
        if (units.Count > 2) units[2] = units[2] with { Name = units[2].Name + " (old name)" };   // rename
        SentState then = sent with
        {
            Players = players, Units = units,
            StartsOn = sent.StartsOn?.AddDays(-1), Ao = "{\"type\":\"Polygon\",\"coordinates\":[]}",
        };
        db.SendJobs.Add(new SendJob
        {
            FactionPlanId = plan.Id, SenderAccountId = DevSeed.Baron, State = SendJobState.Done,
            TrackingEventId = EventId, CreatedAt = now.AddHours(-30), FinishedAt = now.AddHours(-30), SentSnapshotJson = then.ToJson(),
        });
        db.SenderTokens.Add(new SenderToken
        {
            FactionPlanId = plan.Id, AccountId = DevSeed.Baron, TrackingTokenId = Guid.NewGuid(), Name = "BLUFOR Planning: dev", Hint = "laude",
            Cipher = protector.Seal(plan.Id, DevSeed.Baron, new TrackingToken(FakeToken)), CreatedAt = now.AddHours(-30),
        });
        await db.SaveChangesAsync(ct);
        return Ok(new { planId = plan.Id });
    }

    private static bool _gaveCallsign;

    /// <summary>
    /// G02 (#1054): the confirm dialog opens only when no required row blocks the send. The dev roster has one
    /// player with no callsign (Kai Lund), which blocks it, so this gives that player one. DELETE puts it back.
    /// </summary>
    private async Task<IActionResult> SeedReady(FactionPlan plan, CancellationToken ct)
    {
        EventPlayer? kai = await db.EventPlayers.FirstOrDefaultAsync(p => p.FactionPlanId == plan.Id && p.Name == "Kai Lund" && p.Callsign == null, ct);
        if (kai is not null) { kai.Callsign = "KAI"; _gaveCallsign = true; }
        await db.SaveChangesAsync(ct);
        return Ok(new { planId = plan.Id });
    }

    /// <summary>G02b (#1054): a send waiting for its time, on hold because the tile test failed.</summary>
    private async Task<IActionResult> SeedHold(FactionPlan plan, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        db.SendJobs.Add(new SendJob
        {
            FactionPlanId = plan.Id, SenderAccountId = DevSeed.Baron, State = SendJobState.Scheduled, FollowsDate = true,
            DueAt = now.AddHours(20), CreatedAt = now.AddHours(-1), HoldRow = "tileTest", HoldAt = now.AddMinutes(-10),
            HoldReason = "The tile test failed. The map for the side does not load yet.",
        });
        await db.SaveChangesAsync(ct);
        return Ok(new { planId = plan.Id });
    }

    [HttpDelete]
    public async Task<IActionResult> Remove(CancellationToken ct)
    {
        if (!Allowed) return NotFound();
        FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == DevSeed.RavenPlan, ct);
        await Clear(plan.Id, ct);
        if (_gaveCallsign)
        {
            EventPlayer? kai = await db.EventPlayers.FirstOrDefaultAsync(p => p.FactionPlanId == plan.Id && p.Name == "Kai Lund" && p.Callsign == "KAI", ct);
            if (kai is not null) kai.Callsign = null;
            _gaveCallsign = false;
        }
        if (_saved) plan.StartsOn = _startsOnBefore;
        _saved = false;
        await db.SaveChangesAsync(ct);
        return Ok();
    }

    private async Task Clear(Guid planId, CancellationToken ct)
    {
        db.SendJobs.RemoveRange(await db.SendJobs.Where(j => j.FactionPlanId == planId).ToListAsync(ct));
        db.SenderTokens.RemoveRange(await db.SenderTokens.Where(t => t.FactionPlanId == planId).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
    }
}
