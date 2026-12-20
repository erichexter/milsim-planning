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
    /* Read from the one fixture (#985) rather than written here. These ids have to match the fake
     * Tracking server's accounts or signing in lands on nothing, and they used to match only
     * because two files happened to agree. */
    public static Guid Baron => RavenFixture.Account("BARON").Id;
    public static Guid Atlas => RavenFixture.Account("ATLAS").Id;
    public static Guid Viper => RavenFixture.Account("VIPER").Id;
    public static Guid Shade => RavenFixture.Account("SHADE").Id;
    public static Guid RavenPlan => RavenFixture.Plan("RAVEN").Id;
    public static Guid ColdSteelPlan => RavenFixture.Plan("COLD_STEEL").Id;

    public static async Task SeedAsync(IServiceProvider services)
    {
        var db = services.GetRequiredService<AppDbContext>();
        TimeProvider clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        if (!await db.FactionPlans.AnyAsync(p => p.Id == RavenPlan)) await SeedPlansAsync(db, clock.GetUtcNow());
        if (!await db.Platoons.AnyAsync(p => p.FactionPlanId == RavenPlan)) await SeedRavenUnitsAsync(db);
        if (!await db.SendJobs.AnyAsync(j => j.FactionPlanId == ColdSteelPlan)) await SeedStoppedSendAsync(db);
    }

    /// <summary>The zone both seeded events are in. The seed works out "today" in this zone.</summary>
    public const string SeedTimeZone = "America/Chicago";

    /// <summary>
    /// KESTREL RIDGE starts this many days after today. The join link closes at 23:59 two days before the
    /// start (<see cref="Recruiting.RecruitingService.DefaultCloseFor"/>), so at 9 days the link stays open
    /// for at least 7 more days, whatever the time of day.
    /// </summary>
    public const int RavenStartsInDays = 9;

    /// <summary>
    /// The seeded dates, counted from <paramref name="now"/> in <see cref="SeedTimeZone"/> (#1388).
    ///
    /// <para>WHY NOT FIXED DATES. The seed used to say Dec 12-13, 2026. On Dec 11 the join link closed, and
    /// on Dec 13 every e2e test that opened the join page failed with "This link is closed". The dates
    /// now move with the clock, so the event is always the same distance in the future. The gaps are
    /// the old ones: a two-day event, and COLD STEEL 70 days after KESTREL RIDGE.</para>
    ///
    /// <para><paramref name="now"/> comes from the app's own <see cref="TimeProvider"/>, so a test that
    /// sets the clock gets dates from that clock, and "today" is the day in Chicago, not in UTC.</para>
    /// </summary>
    public static (DateOnly RavenStart, DateOnly RavenEnd, DateOnly ColdSteelStart, DateOnly ColdSteelEnd) SeedDates(DateTimeOffset now)
    {
        TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(SeedTimeZone);
        DateOnly today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        DateOnly raven = today.AddDays(RavenStartsInDays);
        DateOnly coldSteel = raven.AddDays(70);
        return (raven, raven.AddDays(1), coldSteel, coldSteel.AddDays(1));
    }

    private static async Task SeedPlansAsync(AppDbContext db, DateTimeOffset now)
    {
        var dates = SeedDates(now);
        RavenFixture.FixtureAccount baron = RavenFixture.Account("BARON");
        RavenFixture.FixtureAccount atlas = RavenFixture.Account("ATLAS");
        RavenFixture.FixtureAccount viper = RavenFixture.Account("VIPER");
        RavenFixture.FixtureAccount shade = RavenFixture.Account("SHADE");
        RavenFixture.FixturePlan ravenSide = RavenFixture.Plan("RAVEN");
        db.Accounts.AddRange(
            new Account { Id = baron.Id, Email = baron.Email, DisplayName = baron.DisplayName, EmailConfirmedAt = now, EmailConfirmedFor = baron.Email, CreatedAt = now.AddMonths(-8), LastSeenAt = now },
            new Account { Id = atlas.Id, Email = atlas.Email, DisplayName = atlas.DisplayName, EmailConfirmedAt = now, EmailConfirmedFor = atlas.Email, CreatedAt = now.AddMonths(-3), LastSeenAt = now },
            // A unit leader, not staff: VIPER signs in to shoot E03. The confirmed address binds the roster row.
            new Account { Id = viper.Id, Email = viper.Email, DisplayName = viper.DisplayName, EmailConfirmedAt = now, EmailConfirmedFor = viper.Email, CreatedAt = now.AddMonths(-2), LastSeenAt = now },
            /* A PLAIN PLAYER (#1047, review M1b m2). No staff role and no unit role. Every player board was shot as
             * BARON, the owner, so the screenshots could not show what a player gets, and B1 (no player could open
             * any player page) never showed in one. SHADE signs in to shoot P05, P06, P08, B02, B03 and MP3. */
            new Account { Id = shade.Id, Email = shade.Email, DisplayName = shade.DisplayName, EmailConfirmedAt = now, EmailConfirmedFor = shade.Email, CreatedAt = now.AddMonths(-1), LastSeenAt = now });

        var raven = new FactionPlan
        {
            Id = RavenPlan,
            EventName = "OP: KESTREL RIDGE",
            StartsOn = dates.RavenStart,
            EndsOn = dates.RavenEnd,
            TimeZone = SeedTimeZone,
            FieldName = "Kestrel Ranch",
            SideName = ravenSide.SideName,
            ShortName = ravenSide.ShortName,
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
            StartsOn = dates.ColdSteelStart,
            EndsOn = dates.ColdSteelEnd,
            TimeZone = SeedTimeZone,
            FieldName = "Cedar Hill Airsoft",
            SideName = ravenSide.SideName,
            ShortName = ravenSide.ShortName,
            SideColor = "#2EC4B6",
            Status = PlanStatus.Draft,
            CreatedAt = now.AddDays(-2),
            UpdatedAt = now,
        };
        coldSteel.Staff.Add(new FactionStaff { AccountId = Baron, Role = StaffRole.Owner, AddedAt = now.AddDays(-2), AddedByAccountId = Baron });

        db.FactionPlans.AddRange(raven, coldSteel);
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// A send that stopped on its points part (board G04), on the second plan, so the G04 screens have a real
    /// job to draw. DEV ONLY (<c>Dev__Seed</c>): it holds no Tracking id and no token, and nothing runs it.
    /// </summary>
    private static async Task SeedStoppedSendAsync(AppDbContext db)
    {
        DateTimeOffset t = new(2026, 12, 7, 18, 0, 0, TimeSpan.Zero);
        var job = new SendJob { FactionPlanId = ColdSteelPlan, SenderAccountId = Baron, State = SendJobState.Stopped, CreatedAt = t,
            Error = "Timed out after 7 of 11. Before retrying we read the points back from Tracking and match by name, so none is added twice." };
        (string Key, SendStepState State, string? Detail, string? Error)[] steps =
        [
            ("game", SendStepState.Done, "OP: COLD STEEL \u00B7 Raven; you and ATLAS added", null),
            ("units", SendStepState.Done, "5 platoons, 14 squads \u00B7 164 players", null),
            ("map", SendStepState.Done, "From your map, set in Raven's game", null),
            ("points", SendStepState.Failed, null, job.Error),
            ("briefing", SendStepState.Pending, null, null),
            ("firstOrder", SendStepState.Pending, null, null),
        ];
        int n = 0;
        foreach (var (key, state, detail, error) in steps)
            job.Steps.Add(new SendStep { Key = key, Order = ++n, State = state, Detail = detail, Error = error, Attempts = 1 });
        string[] log = ["Raven game created", "co-leaders added", "units, 164 members", "boundary, grid, basemap", "points 7/11", "points timeout", "stopped before event briefing"];
        for (int i = 0; i < log.Length; i++)
            job.Log.Add(new SendLogEntry { At = t.AddSeconds(i * 2), Text = log[i] });
        db.SendJobs.Add(job);
        await db.SaveChangesAsync();
    }

    /// <summary>Raven's units and a small roster (README boards H02/H03/B02), so the unit and roster screens have data.</summary>
    private static async Task SeedRavenUnitsAsync(AppDbContext db)
    {
        RavenFixture.FixtureAccount baron = RavenFixture.Account("BARON");
        RavenFixture.FixtureAccount atlas = RavenFixture.Account("ATLAS");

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

        EventPlayer wren = Row("Al Diaz", "al.diaz@example.com", "WREN", squad: viper);
        EventPlayer kai = Row("Kai Lund", "kai.lund@example.com", null);
        db.EventPlayers.AddRange(
            Row(baron.DisplayName, baron.Email, baron.Callsign, command, role: baron.Role, accountId: baron.Id),
            Row(atlas.DisplayName, atlas.Email, atlas.Callsign, command, role: atlas.Role, accountId: atlas.Id),
            Row("Marcus Lee", "marcus.lee@example.com", "KNOX", hammer, unit: UnitRole.PlatoonLeader, role: "Platoon leader"),
            Row("Dana Ruiz", "dana.ruiz@example.com", "VIPER", squad: viper, unit: UnitRole.SquadLeader, role: "Squad leader", accountId: Viper),
            Row("Ed Cole", "ed.cole@example.com", "SHADE", squad: viper, accountId: Shade),
            Row("Rae Lin", "rae.lin@example.com", "MAKO", squad: viper),
            wren,
            Row("Sam Patel", "sam.patel@example.com", "DUKE", squad: dagger, unit: UnitRole.SquadLeader, role: "Squad leader"),
            Row("Ivy Fox", "ivy.fox@example.com", "KITE", squad: dagger),
            Row("Mia Cruz", "mia.cruz@example.com", "JUNO", squad: saber, unit: UnitRole.SquadLeader, role: "Squad leader"),
            Row("Ray Wu", "ray.wu@example.com", "ORCA", squad: saber),
            kai);

        /* Two waiting change requests, so R05 has something to show (#1038): WREN asks to join his
         * team in 1-2, and an unassigned player asks for any squad. */
        db.RosterChangeRequests.AddRange(
            new RosterChangeRequest
            {
                FactionPlanId = RavenPlan, EventPlayer = wren, Kind = "squad", TargetSquadId = dagger.Id,
                Note = "Please put me with my team Bravo-6 in 1-2.", CreatedAt = DateTime.UtcNow.AddMinutes(-12),
            },
            new RosterChangeRequest
            {
                FactionPlanId = RavenPlan, EventPlayer = kai, Kind = "other",
                Note = "I can only make Saturday. Any squad that leaves late is fine.", CreatedAt = DateTime.UtcNow.AddHours(-3),
            });
        await db.SaveChangesAsync();
    }
}
