using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MilsimPlanning.Api.Data.Entities;

namespace MilsimPlanning.Api.Tests.Fixtures;

/// <summary>A signed-in person in a test, with their own HTTP client.</summary>
public sealed record Person(Guid Id, string Email, HttpClient Client);

/// <summary>
/// The people the feature tests need on a plan, made the real way: the owner creates the plan through
/// the API, staff rows and roster rows go into the database, and a player's row is bound by confirming
/// the email (the only way a roster row ever counts, Q18).
/// </summary>
public static class PlanScenario
{
    public static async Task<Person> PersonAsync(this PlanningApiFactory f, string? email = null)
    {
        (Guid id, string mail, HttpClient c, _) = await f.NewUserAsync(email);
        return new Person(id, mail, c);
    }

    /// <summary>A new plan owned by a new person.</summary>
    /// <summary>
    /// A plan and its owner. The owner's address is NOT confirmed by default, because creating a plan
    /// does not require it and several tests depend on that state. Pass <paramref name="confirmOwner"/>
    /// for anything that uploads a file: an upload link needs a confirmed address (B2 narrowed).
    /// </summary>
    public static async Task<(Person Owner, Guid PlanId)> NewPlanAsync(this PlanningApiFactory f,
        string sideName = "Task Force Raven", bool confirmOwner = false, string? shortName = null)
    {
        Person owner = await f.PersonAsync();
        HttpResponseMessage res = await owner.Client.PostAsJsonAsync("api/plans", new { eventName = "OP: KESTREL RIDGE", sideName, shortName });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        Guid planId = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        if (confirmOwner) await f.ConfirmEmailAsync(owner.Client, owner.Email);
        return (owner, planId);
    }

    public static async Task<Person> NewCoLeaderAsync(this PlanningApiFactory f, Guid planId)
    {
        Person p = await f.PersonAsync();
        await f.DbAsync(async db =>
        {
            db.FactionStaff.Add(new FactionStaff { FactionPlanId = planId, AccountId = p.Id, Role = StaffRole.CoLeader, AddedAt = DateTimeOffset.UtcNow });
            return await db.SaveChangesAsync();
        });
        return p;
    }

    /// <summary>A person on the plan's roster whose row is bound because they confirmed the email.</summary>
    public static async Task<(Person Player, Guid RowId)> NewPlayerAsync(this PlanningApiFactory f, Guid planId,
        string name = "Player", string? callsign = null, UnitRole unit = UnitRole.Player)
    {
        Person p = await f.PersonAsync();
        Guid rowId = await f.AddRosterRowAsync(planId, p.Email, name, callsign, unit);
        // Arrives through THIS plan's recruiting link, which is what binds the row (P02b).
        await f.ConfirmEmailAsync(p.Client, p.Email, planId);
        return (p, rowId);
    }

    /// <summary>A roster row nobody has claimed yet (as an import leaves it).</summary>
    public static Task<Guid> AddRosterRowAsync(this PlanningApiFactory f, Guid planId, string email, string name = "Player",
        string? callsign = null, UnitRole unit = UnitRole.Player, Guid? accountId = null) =>
        f.DbAsync(async db =>
        {
            var row = new EventPlayer { FactionPlanId = planId, Email = email.ToLowerInvariant(), Name = name, Callsign = callsign, UnitRole = unit, AccountId = accountId };
            db.EventPlayers.Add(row);
            await db.SaveChangesAsync();
            return row.Id;
        });

    /// <summary>One platoon with one squad, straight into the database.</summary>
    public static Task<(Guid PlatoonId, Guid SquadId)> AddUnitsAsync(this PlanningApiFactory f, Guid planId,
        string platoon = "1st Platoon", string squad = "1-1 Viper") =>
        f.DbAsync(async db =>
        {
            var p = new Platoon { FactionPlanId = planId, Name = platoon, Order = 1 };
            var s = new Squad { Platoon = p, Name = squad, Order = 1 };
            db.Platoons.Add(p);
            db.Squads.Add(s);
            await db.SaveChangesAsync();
            return (p.Id, s.Id);
        });

    public static Task<EventPlayer> RowAsync(this PlanningApiFactory f, Guid rowId) =>
        f.DbAsync(db => Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(db.EventPlayers, p => p.Id == rowId));

    public static async Task<JsonElement> JsonAsync(this HttpResponseMessage res) => await res.Content.ReadFromJsonAsync<JsonElement>();

    public static async Task<string?> ReasonAsync(this HttpResponseMessage res) =>
        (await res.Content.ReadFromJsonAsync<JsonElement>()).TryGetProperty("reason", out JsonElement r) ? r.GetString() : null;
}
