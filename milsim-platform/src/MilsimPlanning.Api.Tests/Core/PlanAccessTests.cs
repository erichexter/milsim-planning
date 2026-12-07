using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Core;

/// <summary>
/// Per-plan staff (S03) instead of global roles: one person can lead one side and play in another, and
/// nobody sees a plan they have no part in.
/// </summary>
public class PlanAccessTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private static object Raven => new
    {
        eventName = "OP: KESTREL RIDGE", startsOn = "2026-12-12", endsOn = "2026-12-13", timeZone = "America/Chicago",
        fieldName = "Kestrel Ranch", sideName = "Task Force Raven", shortName = "Raven", cap = 200,
    };

    private static async Task<Guid> CreateAsync(HttpClient c, object? body = null)
    {
        HttpResponseMessage res = await c.PostAsJsonAsync("api/plans", body ?? Raven);
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private async Task AddStaffAsync(Guid planId, Guid accountId, StaffRole role) =>
        await _f.DbAsync(async db =>
        {
            db.FactionStaff.Add(new FactionStaff { FactionPlanId = planId, AccountId = accountId, Role = role, AddedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            return 0;
        });

    private async Task AddRosterAsync(Guid planId, string email, UnitRole unit = UnitRole.Player, Guid? accountId = null) =>
        await _f.DbAsync(async db =>
        {
            db.EventPlayers.Add(new EventPlayer { FactionPlanId = planId, Email = email, Name = "Player", UnitRole = unit, AccountId = accountId });
            await db.SaveChangesAsync();
            return 0;
        });

    [Fact]
    public async Task The_creator_owns_the_plan_and_sees_it_under_sides_I_lead()
    {
        (Guid id, _, HttpClient c, _) = await _f.NewUserAsync();
        Guid planId = await CreateAsync(c);

        JsonElement mine = await c.GetFromJsonAsync<JsonElement>("api/plans");
        mine.GetProperty("lead").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).Should().Contain(planId);
        (await c.GetFromJsonAsync<JsonElement>($"api/plans/{planId}")).GetProperty("myRole").GetString().Should().Be("owner");

        var staff = await _f.DbAsync(db => db.FactionStaff.Where(s => s.FactionPlanId == planId).ToListAsync());
        staff.Should().ContainSingle().Which.Should().Match<FactionStaff>(s => s.AccountId == id && s.Role == StaffRole.Owner);
    }

    [Fact]
    public async Task A_stranger_gets_404_on_every_plan_route()
    {
        (_, _, HttpClient owner, _) = await _f.NewUserAsync();
        Guid planId = await CreateAsync(owner);
        (_, _, HttpClient stranger, _) = await _f.NewUserAsync();

        (await stranger.GetAsync($"api/plans/{planId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.PutAsJsonAsync($"api/plans/{planId}", Raven)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.GetAsync($"api/plans/{planId}/staff")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.PostAsJsonAsync($"api/plans/{planId}/copy", new { })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        JsonElement mine = await stranger.GetFromJsonAsync<JsonElement>("api/plans");
        mine.GetProperty("lead").GetArrayLength().Should().Be(0);
        mine.GetProperty("playIn").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task A_co_leader_edits_and_sees_the_plan_under_sides_I_help_plan()
    {
        (_, _, HttpClient owner, _) = await _f.NewUserAsync();
        Guid planId = await CreateAsync(owner);
        (Guid atlas, _, HttpClient c, _) = await _f.NewUserAsync();
        await AddStaffAsync(planId, atlas, StaffRole.CoLeader);

        (await c.GetFromJsonAsync<JsonElement>("api/plans")).GetProperty("helpPlan").EnumerateArray()
            .Select(p => p.GetProperty("id").GetGuid()).Should().Contain(planId);
        (await c.PutAsJsonAsync($"api/plans/{planId}", new { eventName = "OP: KESTREL RIDGE II", sideName = "Task Force Raven" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await c.GetAsync($"api/plans/{planId}/staff")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_rostered_email_counts_only_after_Planning_confirmed_it()
    {
        (_, _, HttpClient owner, _) = await _f.NewUserAsync();
        Guid planId = await CreateAsync(owner);
        (Guid playerId, string email, HttpClient player, _) = await _f.NewUserAsync();
        // Bound by email, as an import or a first registrant would bind it, but not confirmed (B2).
        await AddRosterAsync(planId, email, accountId: playerId);

        (await player.GetAsync($"api/plans/{planId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await player.GetFromJsonAsync<JsonElement>("api/plans")).GetProperty("playIn").GetArrayLength().Should().Be(0);

        await _f.ConfirmEmailAsync(player, email);
        JsonElement plan = await player.GetFromJsonAsync<JsonElement>($"api/plans/{planId}");
        plan.GetProperty("myRole").GetString().Should().Be("player");
        (await player.GetFromJsonAsync<JsonElement>("api/plans")).GetProperty("playIn").EnumerateArray()
            .Select(p => p.GetProperty("id").GetGuid()).Should().Contain(planId);
    }

    /// <summary>
    /// #1133: the account says whether My plans has anything, so a new account sees O02 with no flash.
    /// The flag must give the same answer as the list for every way a plan reaches a person, or the
    /// wrong first screen shows. Each case reads both and compares; the new account is the control.
    /// </summary>
    [Fact]
    public async Task The_account_says_whether_the_person_has_any_plan_in_step_with_the_list()
    {
        static async Task<(bool Flag, int Listed)> ReadAsync(HttpClient c)
        {
            bool flag = (await c.GetFromJsonAsync<JsonElement>("api/account")).GetProperty("hasAnyPlan").GetBoolean();
            JsonElement l = await c.GetFromJsonAsync<JsonElement>("api/plans");
            return (flag, l.GetProperty("lead").GetArrayLength() + l.GetProperty("helpPlan").GetArrayLength() + l.GetProperty("playIn").GetArrayLength());
        }

        (_, _, HttpClient owner, _) = await _f.NewUserAsync();
        Guid planId = await CreateAsync(owner);
        (_, _, HttpClient fresh, _) = await _f.NewUserAsync();
        (Guid coId, _, HttpClient co, _) = await _f.NewUserAsync();
        await AddStaffAsync(planId, coId, StaffRole.CoLeader);
        (Guid pid, string pemail, HttpClient player, _) = await _f.NewUserAsync();
        await AddRosterAsync(planId, pemail, accountId: pid);

        (bool flag, int listed) = await ReadAsync(fresh);
        (flag, listed).Should().Be((false, 0), "a new account has no plan: this is the first-run control");
        (flag, listed) = await ReadAsync(owner);
        (flag, listed).Should().Be((true, 1));
        (flag, listed) = await ReadAsync(co);
        (flag, listed).Should().Be((true, 1));
        // A roster row with an unconfirmed email is not a plan yet, in the flag or in the list.
        (flag, listed) = await ReadAsync(player);
        (flag, listed).Should().Be((false, 0));
        await _f.ConfirmEmailAsync(player, pemail);
        (flag, listed) = await ReadAsync(player);
        (flag, listed).Should().Be((true, 1));
    }

    [Fact]
    public async Task Players_and_unit_leaders_can_read_but_not_edit_or_see_staff()
    {
        (_, _, HttpClient owner, _) = await _f.NewUserAsync();
        Guid planId = await CreateAsync(owner);
        (_, string email, HttpClient knox, _) = await _f.NewUserAsync();
        await AddRosterAsync(planId, email, UnitRole.PlatoonLeader);
        await _f.ConfirmEmailAsync(knox, email, planId);   // arrives via this plan's link, so the row binds

        (await knox.GetFromJsonAsync<JsonElement>($"api/plans/{planId}")).GetProperty("myRole").GetString().Should().Be("platoonLeader");
        (await knox.PutAsJsonAsync($"api/plans/{planId}", Raven)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await knox.GetAsync($"api/plans/{planId}/staff")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await knox.PostAsJsonAsync($"api/plans/{planId}/copy", new { })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task One_person_leads_one_side_and_plays_in_another()
    {
        (_, string baronEmail, HttpClient baron, _) = await _f.NewUserAsync();
        await _f.ConfirmEmailAsync(baron, baronEmail);
        Guid ravenId = await CreateAsync(baron);

        (_, _, HttpClient other, _) = await _f.NewUserAsync();
        Guid otherPlan = await CreateAsync(other, new { eventName = "OP: COLD STEEL", sideName = "Viper Company" });
        await AddRosterAsync(otherPlan, baronEmail);
        // Binding happens at confirmation; BARON confirmed before he was added, so bind as a later claim would.
        await _f.DbAsync(db => db.EventPlayers.Where(p => p.FactionPlanId == otherPlan)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.AccountId, db.Accounts.Where(a => a.Email == baronEmail).Select(a => (Guid?)a.Id).First())));

        JsonElement mine = await baron.GetFromJsonAsync<JsonElement>("api/plans");
        mine.GetProperty("lead").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).Should().Contain(ravenId);
        mine.GetProperty("playIn").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).Should().Contain(otherPlan);
        (await baron.PutAsJsonAsync($"api/plans/{otherPlan}", new { eventName = "x", sideName = "y" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Copying_a_plan_makes_the_copier_its_owner_and_copies_no_players()
    {
        (_, _, HttpClient owner, _) = await _f.NewUserAsync();
        Guid source = await CreateAsync(owner);
        (Guid atlas, _, HttpClient coLeader, _) = await _f.NewUserAsync();
        await AddStaffAsync(source, atlas, StaffRole.CoLeader);
        await AddRosterAsync(source, "someone@example.com");

        HttpResponseMessage res = await coLeader.PostAsJsonAsync($"api/plans/{source}/copy", new { copyInfoSectionIds = Array.Empty<Guid>() });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        JsonElement copy = await res.Content.ReadFromJsonAsync<JsonElement>();
        Guid copyId = copy.GetProperty("id").GetGuid();
        copy.GetProperty("myRole").GetString().Should().Be("owner");
        copy.GetProperty("startsOn").ValueKind.Should().Be(JsonValueKind.Null);

        // The old duplicate added no membership and locked its maker out. Now the maker can open it.
        (await coLeader.GetAsync($"api/plans/{copyId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _f.DbAsync(db => db.EventPlayers.CountAsync(p => p.FactionPlanId == copyId))).Should().Be(0);
        (await owner.GetAsync($"api/plans/{copyId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_plan_has_exactly_one_owner_in_the_database()
    {
        (Guid ownerId, _, HttpClient owner, _) = await _f.NewUserAsync();
        Guid planId = await CreateAsync(owner);
        (Guid other, _, _, _) = await _f.NewUserAsync();
        Func<Task> second = () => AddStaffAsync(planId, other, StaffRole.Owner);
        await second.Should().ThrowAsync<DbUpdateException>();
        ownerId.Should().NotBe(other);
    }

    [Fact]
    public async Task Changes_land_in_the_activity_log_with_how_they_were_made()
    {
        (Guid id, string email, HttpClient web, _) = await _f.NewUserAsync();
        Guid planId = await CreateAsync(web);
        HttpClient bot = _f.ClientWith(_f.Tracking.ApiToken(id, email, name: "Claude on BARON's laptop"));
        (await bot.PutAsJsonAsync($"api/plans/{planId}", Raven)).StatusCode.Should().Be(HttpStatusCode.OK);

        var log = await _f.DbAsync(db => db.PlanActivities.Where(a => a.FactionPlanId == planId).OrderBy(a => a.At).ThenBy(a => a.Action).ToListAsync());
        log.Should().Contain(a => a.Action == "plan.created" && a.Via == "web" && a.AccountId == id);
        log.Should().Contain(a => a.Action == "plan.updated" && a.Via == "AI assistant (Claude on BARON's laptop)");
    }

    [Fact]
    public async Task An_account_can_own_at_most_50_plans()
    {
        (Guid id, _, HttpClient c, _) = await _f.NewUserAsync();
        await _f.DbAsync(async db =>
        {
            for (int i = 0; i < 50; i++)
            {
                var p = new FactionPlan { Id = Guid.NewGuid(), EventName = $"OP {i}", SideName = "Raven", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
                p.Staff.Add(new FactionStaff { AccountId = id, Role = StaffRole.Owner, AddedAt = DateTimeOffset.UtcNow });
                db.FactionPlans.Add(p);
            }
            await db.SaveChangesAsync();
            return 0;
        });
        HttpResponseMessage res = await c.PostAsJsonAsync("api/plans", Raven);
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString().Should().Be("tooManyPlans");
    }

    [Theory]
    [InlineData("{\"eventName\":\"\",\"sideName\":\"Raven\"}", "eventNameBlank")]
    [InlineData("{\"eventName\":\"OP\",\"sideName\":\" \"}", "sideNameBlank")]
    [InlineData("{\"eventName\":\"OP\",\"sideName\":\"Raven\",\"startsOn\":\"2026-12-13\",\"endsOn\":\"2026-12-12\"}", "endsBeforeStart")]
    [InlineData("{\"eventName\":\"OP\",\"sideName\":\"Raven\",\"timeZone\":\"Mars/Olympus\"}", "badTimeZone")]
    [InlineData("{\"eventName\":\"OP\",\"sideName\":\"Raven\",\"eventSiteUrl\":\"javascript:alert(1)\"}", "badUrl")]
    [InlineData("{\"eventName\":\"OP\",\"sideName\":\"Raven\",\"sideColor\":\"red\"}", "badColor")]
    [InlineData("{\"eventName\":\"OP\",\"sideName\":\"Raven\",\"cap\":0}", "badCap")]
    public async Task Plan_facts_are_validated(string json, string reason)
    {
        (_, _, HttpClient c, _) = await _f.NewUserAsync();
        HttpResponseMessage res = await c.PostAsync("api/plans", new StringContent(json, System.Text.Encoding.UTF8, "application/json"));
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString().Should().Be(reason);
    }
}
