using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Data;

/// <summary>
/// Development only (<c>Dev:Seed=true</c>): the README's one fixture, trimmed to M0. BARON (Chris Tan)
/// leads Task Force Raven at OP: KESTREL RIDGE; ATLAS (Jo Park) co-leads. The account ids match the
/// fake Tracking server in tools/fake-tracking, so signing in there lands on these rows. Idempotent.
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
        if (await db.FactionPlans.AnyAsync(p => p.Id == RavenPlan)) return;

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
}
