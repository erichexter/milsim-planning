using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Data;

/// <summary>
/// Development only (<c>Dev:Seed=true</c>): the README's one fixture, trimmed to M0. BARON (Chris Tan)
/// leads Task Force Raven at OP: KESTREL RIDGE; ATLAS (Jo Park) co-leads; KNOX leads 1st Platoon "Hammer";
/// VIPER (Dana Ruiz) leads squad 1-1 Viper. The account ids match the fake Tracking server in
/// tools/fake-tracking, so signing in there lands on these rows. Only BARON and ATLAS have accounts there,
/// so only their roster rows are bound. Idempotent: each part is added only when it is missing.
/// </summary>
public static class DevSeed
{
    public static readonly Guid Baron = Guid.Parse("11111111-1111-4111-8111-111111111111");
    public static readonly Guid Atlas = Guid.Parse("22222222-2222-4222-8222-222222222222");
    public static readonly Guid RavenPlan = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    public static readonly Guid ColdSteelPlan = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000002");

    public static async Task SeedAsync(IServiceProvider services)
    {
        var db = services.GetRequiredService<AppDbContext>();
        if (!await db.FactionPlans.AnyAsync(p => p.Id == RavenPlan)) await SeedPlansAsync(db);
        if (!await db.Platoons.AnyAsync(p => p.FactionPlanId == RavenPlan)) await SeedRavenUnitsAsync(db);
    }

    private static async Task SeedPlansAsync(AppDbContext db)
    {

        DateTimeOffset now = DateTimeOffset.UtcNow;
        db.Accounts.AddRange(
            new Account { Id = Baron, Email = "ctan@example.com", DisplayName = "Chris Tan", EmailConfirmedAt = now, EmailConfirmedFor = "ctan@example.com", CreatedAt = now.AddMonths(-8), LastSeenAt = now },
            new Account { Id = Atlas, Email = "jo.park@example.com", DisplayName = "Jo Park", EmailConfirmedAt = now, EmailConfirmedFor = "jo.park@example.com", CreatedAt = now.AddMonths(-3), LastSeenAt = now });

        var raven = new FactionPlan
        {
            Id = RavenPlan,
            EventName = "OP: KESTREL RIDGE",
            StartsOn = new DateOnly(2026, 12, 12),
            EndsOn = new DateOnly(2026, 12, 13),
            TimeZone = "America/Chicago",
            FieldName = "Kestrel Ranch",
            SideName = "Task Force Raven",
            ShortName = "Raven",
            SideColor = "#2EC4B6",
            OpforName = "OPFOR",
            Cap = 200,
            Status = PlanStatus.Recruiting,
            CreatedAt = now.AddDays(-20),
            UpdatedAt = now,
        };
        raven.Staff.Add(new FactionStaff { AccountId = Baron, Role = StaffRole.Owner, AddedAt = now.AddDays(-20), AddedByAccountId = Baron });
        raven.Staff.Add(new FactionStaff { AccountId = Atlas, Role = StaffRole.CoLeader, AddedAt = now.AddDays(-18), AddedByAccountId = Baron });

        var coldSteel = new FactionPlan
        {
            Id = ColdSteelPlan,
            EventName = "OP: COLD STEEL",
            StartsOn = new DateOnly(2027, 2, 20),
            EndsOn = new DateOnly(2027, 2, 21),
            TimeZone = "America/Chicago",
            FieldName = "Cedar Hill Airsoft",
            SideName = "Task Force Raven",
            ShortName = "Raven",
            SideColor = "#2EC4B6",
            Status = PlanStatus.Draft,
            CreatedAt = now.AddDays(-2),
            UpdatedAt = now,
        };
        coldSteel.Staff.Add(new FactionStaff { AccountId = Baron, Role = StaffRole.Owner, AddedAt = now.AddDays(-2), AddedByAccountId = Baron });

        db.FactionPlans.AddRange(raven, coldSteel);
        await db.SaveChangesAsync();
    }

    /// <summary>Raven's units and a small roster (README boards H02/H03/B02), so the unit and roster screens have data.</summary>
    private static async Task SeedRavenUnitsAsync(AppDbContext db)
    {
        var command = new Platoon { FactionPlanId = RavenPlan, Name = "Command", Order = 1, IsCommandElement = true };
        var hammer = new Platoon { FactionPlanId = RavenPlan, Name = "1st Platoon \u201cHammer\u201d", Order = 2 };
        var viper = new Squad { Platoon = hammer, Name = "1-1 Viper", Order = 1 };
        var dagger = new Squad { Platoon = hammer, Name = "1-2 Dagger", Order = 2 };
        var saber = new Squad { Platoon = hammer, Name = "1-3 Saber", Order = 3 };
        db.Platoons.AddRange(command, hammer);
        db.Squads.AddRange(viper, dagger, saber);

        EventPlayer Row(string name, string email, string? callsign, Platoon? platoon = null, Squad? squad = null,
            UnitRole unit = UnitRole.Player, string? role = null, Guid? accountId = null) => new()
        {
            FactionPlanId = RavenPlan, Name = name, Email = email, Callsign = callsign, TeamAffiliation = "Bravo-6",
            Platoon = squad?.Platoon ?? platoon, Squad = squad, UnitRole = unit, Role = role, AccountId = accountId,
        };

        db.EventPlayers.AddRange(
            Row("Chris Tan", "ctan@example.com", "BARON", command, role: "Faction leader", accountId: Baron),
            Row("Jo Park", "jo.park@example.com", "ATLAS", command, role: "Co-leader", accountId: Atlas),
            Row("Marcus Lee", "marcus.lee@example.com", "KNOX", hammer, unit: UnitRole.PlatoonLeader, role: "Platoon leader"),
            Row("Dana Ruiz", "dana.ruiz@example.com", "VIPER", squad: viper, unit: UnitRole.SquadLeader, role: "Squad leader"),
            Row("Ed Cole", "ed.cole@example.com", "SHADE", squad: viper),
            Row("Rae Lin", "rae.lin@example.com", "MAKO", squad: viper),
            Row("Al Diaz", "al.diaz@example.com", "WREN", squad: viper),
            Row("Sam Patel", "sam.patel@example.com", "DUKE", squad: dagger, unit: UnitRole.SquadLeader, role: "Squad leader"),
            Row("Ivy Fox", "ivy.fox@example.com", "KITE", squad: dagger),
            Row("Mia Cruz", "mia.cruz@example.com", "JUNO", squad: saber, unit: UnitRole.SquadLeader, role: "Squad leader"),
            Row("Ray Wu", "ray.wu@example.com", "ORCA", squad: saber),
            Row("Kai Lund", "kai.lund@example.com", null));
        await db.SaveChangesAsync();
    }
}
