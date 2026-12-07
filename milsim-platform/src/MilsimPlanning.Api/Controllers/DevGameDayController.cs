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
    public async Task<IActionResult> Seed(CancellationToken ct)
    {
        if (!Allowed) return NotFound();
        FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == DevSeed.RavenPlan, ct);
        await Clear(plan.Id, ct);

        if (!_saved) { _startsOnBefore = plan.StartsOn; _saved = true; }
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

    [HttpDelete]
    public async Task<IActionResult> Remove(CancellationToken ct)
    {
        if (!Allowed) return NotFound();
        FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == DevSeed.RavenPlan, ct);
        await Clear(plan.Id, ct);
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
