using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>What <see cref="SendFixture.ReadyAsync"/> built, so a test can name its parts.</summary>
public sealed record ReadySide(Guid FirstPlatoon, Guid ViperSquad, Guid CobraSquad, Guid SecondPlatoon, Guid EmptyPlatoon, Person Atlas, Person Dana);

/// <summary>
/// A side that passes every row of the send check and has something of each kind to send (#1051):
/// platoons and squads (one platoon empty), players who are confirmed and not, a place nobody claimed, a
/// co-leader, an AO, and points and zones for the side, a platoon, a squad, an empty platoon and
/// leaders only. The names say what each should do: "Leaders cache" must never reach Tracking.
/// </summary>
public static class SendFixture
{
    public const string Square = """{"type":"Polygon","coordinates":[[[-97.753,30.247],[-97.744,30.2462],[-97.7448,30.253],[-97.753,30.247]]]}""";

    /// <summary>
    /// Waits until no send job is Queued or Running, and throws if one never settles. A test that ends
    /// with a live job leaves it for the next host on the same database to run (#1282).
    /// </summary>
    public static async Task SettleAsync(PlanningApiFactory f, TimeSpan limit)
    {
        DateTime until = DateTime.UtcNow + limit;
        while (true)
        {
            int live = await f.DbAsync(db => db.SendJobs.CountAsync(j => j.State == SendJobState.Queued || j.State == SendJobState.Running));
            if (live == 0) return;
            if (DateTime.UtcNow > until) throw new TimeoutException($"{live} send job(s) were still live at the end of the test");
            await Task.Delay(50);
        }
    }

    /// <summary>
    /// Settles every send, then disposes the host, and disposes it even when a send never settles. Every test
    /// class that starts a send ends with this and not with a bare DisposeAsync (#1312), so no class can
    /// leak a live job into the next host. <see cref="SendDrainGuardTests"/> fails a class that forgets.
    /// </summary>
    public static async Task DisposeSettledAsync(PlanningApiFactory f)
    {
        try { await SettleAsync(f, TimeSpan.FromSeconds(60)); }
        finally { await f.DisposeAsync(); }
    }

    /// <summary>For <c>await using var cleanup = SendFixture.Drained(f);</c>: the same drain-then-dispose at the end of a test body.</summary>
    public static IAsyncDisposable Drained(PlanningApiFactory f) => new DrainOnDispose(f);

    private sealed class DrainOnDispose(PlanningApiFactory f) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(DisposeSettledAsync(f));
    }

    public static async Task<ReadySide> ReadyAsync(PlanningApiFactory f, Person owner, Guid planId)
    {
        await f.DbAsync(async db =>
        {
            FactionPlan p = await db.FactionPlans.SingleAsync(x => x.Id == planId);
            p.StartsOn = new DateOnly(2026, 12, 12); p.StartsAtTime = new TimeOnly(9, 0);
            p.EndsOn = new DateOnly(2026, 12, 13); p.EndsAtTime = new TimeOnly(13, 0);
            p.TimeZone = "America/Chicago"; p.ShortName = "Raven"; p.FieldName = "Kestrel Ranch";
            // Most send tests were written when every player runs Tracking (#1207). The new default is one per squad, so say it here.
            p.TrackingRunners = TrackingRunners.EveryPlayer;
            await db.SaveChangesAsync();
            return 0;
        });
        (await owner.Client.PutAsync($"api/plans/{planId}/map/boundary", JsonContent.Create(JsonDocument.Parse(Square).RootElement))).EnsureSuccessStatusCode();
        (await owner.Client.PutAsJsonAsync($"api/plans/{planId}/map/grid", new { mode = "Military", cellMeters = 100 })).EnsureSuccessStatusCode();
        (await owner.Client.PostAsync($"api/plans/{planId}/map/tile-test", null)).EnsureSuccessStatusCode();

        Person atlas = await f.NewCoLeaderAsync(planId);
        await f.ConfirmEmailAsync(atlas.Client, atlas.Email);
        await f.DbAsync(async db => { (await db.Accounts.SingleAsync(a => a.Id == atlas.Id)).DisplayName = "Atlas Smith"; await db.SaveChangesAsync(); return 0; });

        (Guid p1, Guid viper, Guid cobra, Guid p2, Guid p3) = await f.DbAsync(async db =>
        {
            var a = new Platoon { FactionPlanId = planId, Name = "1st Platoon", Order = 1 };
            var v = new Squad { Platoon = a, Name = "1-1 Viper", Order = 1 };
            var c = new Squad { Platoon = a, Name = "1-2 Cobra", Order = 2 };
            var b = new Platoon { FactionPlanId = planId, Name = "2nd Platoon", Order = 2 };
            var e = new Platoon { FactionPlanId = planId, Name = "3rd Platoon", Order = 3 };
            db.Platoons.AddRange(a, b, e);
            db.Squads.AddRange(v, c);
            await db.SaveChangesAsync();
            return (a.Id, v.Id, c.Id, b.Id, e.Id);
        });

        // Dana is confirmed (bound to an account), so her Squad leader role goes through. The others are not.
        (Person dana, Guid danaRow) = await f.NewPlayerAsync(planId, "Dana Ruiz", "VIPER", UnitRole.SquadLeader);
        await f.ConfirmEmailAsync(dana.Client, dana.Email, planId);
        await f.DbAsync(async db => { EventPlayer r = await db.EventPlayers.SingleAsync(x => x.Id == danaRow); r.SquadId = viper; r.PlatoonId = p1; await db.SaveChangesAsync(); return 0; });

        Guid sam = await f.AddRosterRowAsync(planId, "sam@example.com", "Sam Cole", "MAKO", UnitRole.PlatoonLeader);
        Guid kai = await f.AddRosterRowAsync(planId, "kai@example.com", "Kai Lund", "KITE");
        await f.AddRosterRowAsync(planId, "larry@example.com", "Larry Loose", "LARRY");
        await f.AddRosterRowAsync(planId, owner.Email, "The Sender", "BARON");   // the sender is on their own roster: must not be re-imported
        await f.DbAsync(async db =>
        {
            (await db.EventPlayers.SingleAsync(x => x.Id == sam)).PlatoonId = p2;
            EventPlayer k = await db.EventPlayers.SingleAsync(x => x.Id == kai); k.SquadId = cobra; k.PlatoonId = p1;
            db.EventPlayers.Add(new EventPlayer { FactionPlanId = planId, Name = "Name only" });                                                              // a place: no email
            db.EventPlayers.Add(new EventPlayer { FactionPlanId = planId, Name = "Waitlisted", Email = "w@example.com", Callsign = "WAIT", Status = RosterStatus.Waitlisted });
            await db.SaveChangesAsync();
            return 0;
        });

        async Task Poi(string name, object audience) => (await owner.Client.PostAsJsonAsync($"api/plans/{planId}/map/pois",
            new { icon = "Rally", color = 0x22c55e, latE7 = 302_500_000, lonE7 = -977_500_000, radiusM = 0, objective = false, name, audience })).EnsureSuccessStatusCode();
        async Task Zone(string label, object audience) => (await owner.Client.PostAsJsonAsync($"api/plans/{planId}/map/zones",
            new { type = "Staging", polygon = JsonDocument.Parse(Square).RootElement, label, audience })).EnsureSuccessStatusCode();
        await Poi("Rally point", new { scope = "Faction" });
        await Poi("Platoon cache", new { scope = "Platoon", unitId = p1 });
        await Poi("Squad RP", new { scope = "Squad", unitId = viper });
        await Poi("Empty platoon point", new { scope = "Platoon", unitId = p3 });
        await Poi("Leaders cache", new { scope = "Leaders" });
        await Zone("Raven spawn", new { scope = "Faction" });
        await Zone("1st Platoon zone", new { scope = "Platoon", unitId = p1 });
        await Zone("Leaders zone", new { scope = "Leaders" });

        return new ReadySide(p1, viper, cobra, p2, p3, atlas, dana);
    }

    /// <summary>
    /// Makes a roster row's email confirmed: an account that confirmed this address, bound to the row. The ready side leaves
    /// Sam, Kai and Larry unconfirmed, as an import does. Tests about the player mail confirm them, because we mail
    /// confirmed players only (M1c review M7).
    /// </summary>
    public static async Task ConfirmRowAsync(PlanningApiFactory f, Guid planId, string email)
    {
        await f.DbAsync(async db =>
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            var a = new Account { Id = Guid.NewGuid(), Email = email.ToLowerInvariant(), EmailConfirmedAt = now, EmailConfirmedFor = email.ToLowerInvariant(), CreatedAt = now, LastSeenAt = now };
            db.Accounts.Add(a);
            (await db.EventPlayers.SingleAsync(p => p.FactionPlanId == planId && p.Email == email.ToLowerInvariant())).AccountId = a.Id;
            await db.SaveChangesAsync();
            return 0;
        });
    }
}
