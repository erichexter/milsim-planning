using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;

namespace MilsimPlanning.Api.Fields;

public sealed record NewField(string? Name, string? Location);
public sealed record FieldDetails(string? Name, string? Location, string? FpsLimits, string? EyeProtection, string? WaiverUrl);
public sealed record AddFieldStaff(string? Email);
public sealed record FieldMapSource(Guid? PlanId);

public sealed record MyField(Guid Id, string Name, string? Location, string Role);
public sealed record FieldMapView(JsonElement? Boundary, int Points, string Basemap);
public sealed record FieldStaffView(Guid AccountId, string Name, string Role);
/// <summary>One line on K00. <c>EventId</c> is the field event of two sides (#1088); K02's page opens it (#1089).</summary>
public sealed record FieldEventView(Guid PlanId, string EventName, DateOnly? StartsOn, string Status, int Players, int? Cap, bool CanOpen, Guid? EventId = null);
public sealed record FieldView(
    Guid Id, string Name, string? Location, string Role,
    FieldMapView? Map, string? FpsLimits, string? EyeProtection, string? WaiverUrl,
    IReadOnlyList<FieldStaffView> Staff, IReadOnlyList<FieldEventView> Events);

/// <summary>
/// The field page, K00 (path B, #1087): map, rules, waiver link, field staff, a transferable owner,
/// and the events held there.
///
/// <para>ACCESS. Only the field's own staff see a field. Anybody else gets the same 404 as a field
/// that does not exist, so ids cannot be probed. The owner alone changes who is on the staff and
/// hands the field on; any staff member edits the map and the rules, because "can run events" is
/// what K00 says staff do.</para>
/// </summary>
public sealed class FieldService(AppDbContext db, ICurrentUser me, IPlanAccess access, TimeProvider clock)
{
    /// <summary>A ceiling, so one account cannot fill the table. A real field owner has one or two.</summary>
    public const int MaxOwnedFields = 20;

    public async Task<IReadOnlyList<MyField>> MineAsync(CancellationToken ct) =>
        (await db.FieldStaff
            .Where(s => s.AccountId == me.AccountId)
            .OrderBy(s => s.Field.Name)
            .Select(s => new { s.FieldId, s.Field.Name, s.Field.Location, s.Role })
            .ToListAsync(ct))
        .Select(s => new MyField(s.FieldId, s.Name, s.Location, RoleName(s.Role)))
        .ToList();

    public async Task<FieldView> CreateAsync(NewField body, CancellationToken ct)
    {
        string name = Problems.Required(body.Name, "name", "the field's name", 200);
        string? location = Problems.Optional(body.Location, "location", 200);

        if (!await db.Accounts.AnyAsync(a => a.Id == me.AccountId, ct))
            throw new InvalidOperationException("The signed-in account has no Planning row.");
        int owned = await db.FieldStaff.CountAsync(s => s.AccountId == me.AccountId && s.Role == FieldRole.Owner, ct);
        if (owned >= MaxOwnedFields)
            throw new ApiProblemException(409, "tooManyFields", $"An account can own at most {MaxOwnedFields} fields.");

        DateTimeOffset now = clock.GetUtcNow();
        Field field = new() { Id = Guid.NewGuid(), Name = name, Location = location, CreatedAt = now, UpdatedAt = now };
        field.Staff.Add(new FieldStaff { AccountId = me.AccountId, Role = FieldRole.Owner, AddedAt = now });
        db.Fields.Add(field);
        await db.SaveChangesAsync(ct);
        return await ViewAsync(field.Id, ct);
    }

    public async Task<FieldView> ViewAsync(Guid fieldId, CancellationToken ct)
    {
        FieldRole role = await RequireAsync(fieldId, FieldRole.Staff, ct);
        Field f = await db.Fields.AsNoTracking().FirstAsync(x => x.Id == fieldId, ct);

        var staff = await db.FieldStaff
            .Where(s => s.FieldId == fieldId)
            .Select(s => new { s.AccountId, s.Account.DisplayName, s.Account.Email, s.Role, s.AddedAt })
            .ToListAsync(ct);

        /* The owner first, then staff in the order they joined, as on S03. A name, never an address:
         * K00 shows "Sam Cole", and staff do not need each other's email. */
        var staffRows = staff
            .OrderByDescending(s => s.Role == FieldRole.Owner).ThenBy(s => s.AddedAt)
            .Select(s => new FieldStaffView(s.AccountId, string.IsNullOrWhiteSpace(s.DisplayName) ? s.Email : s.DisplayName!, RoleName(s.Role)))
            .ToList();

        return new FieldView(f.Id, f.Name, f.Location, RoleName(role), Map(f), f.FpsLimits, f.EyeProtection, f.WaiverUrl,
            staffRows, await EventsAsync(fieldId, ct));
    }

    public async Task<FieldView> UpdateAsync(Guid fieldId, FieldDetails body, CancellationToken ct)
    {
        await RequireAsync(fieldId, FieldRole.Staff, ct);
        Field f = await db.Fields.FirstAsync(x => x.Id == fieldId, ct);

        f.Name = Problems.Required(body.Name, "name", "the field's name", 200);
        f.Location = Problems.Optional(body.Location, "location", 200);
        f.FpsLimits = Problems.Optional(body.FpsLimits, "fpsLimits", 300);
        f.EyeProtection = Problems.Optional(body.EyeProtection, "eyeProtection", 300);
        f.WaiverUrl = WaiverLink(body.WaiverUrl);
        f.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return await ViewAsync(fieldId, ct);
    }

    /// <summary>
    /// Keep a plan's map as the field's map. The plan must be one the caller leads: a field's staff
    /// do not get to read the map of a side they are not on.
    /// </summary>
    public async Task<FieldView> MapFromPlanAsync(Guid fieldId, Guid planId, CancellationToken ct)
    {
        await RequireAsync(fieldId, FieldRole.Staff, ct);
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);

        var plan = await db.FactionPlans.AsNoTracking()
            .Where(p => p.Id == planId)
            .Select(p => new { p.AoBoundaryGeoJson, p.BasemapJson })
            .FirstAsync(ct);
        if (plan.AoBoundaryGeoJson is null)
            throw new ApiProblemException(409, "noAo", "That event has no AO yet. Draw it in the map editor first.");

        Field f = await db.Fields.FirstAsync(x => x.Id == fieldId, ct);
        f.AoBoundaryGeoJson = plan.AoBoundaryGeoJson;
        f.BasemapJson = plan.BasemapJson;
        f.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return await ViewAsync(fieldId, ct);
    }

    // ── Staff ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Add somebody who already has a BLUFOR account. Owner only.
    ///
    /// <para>No invitation email in this first version: a field's staff are a handful of people the
    /// owner knows, and they sign up first. The refusal says so, in words the owner can pass on.</para>
    /// </summary>
    public async Task<FieldView> AddStaffAsync(Guid fieldId, AddFieldStaff body, CancellationToken ct)
    {
        await RequireAsync(fieldId, FieldRole.Owner, ct);
        string email = (body.Email ?? "").Trim().ToLowerInvariant();
        if (email.Length == 0) throw new ApiProblemException(400, "noEmail", "Type their email address.");
        if (!email.Contains('@') || email.Length > 320)
            throw new ApiProblemException(400, "badEmail", "That does not look like an email address.");

        Guid? accountId = await db.Accounts.Where(a => a.Email == email).Select(a => (Guid?)a.Id).FirstOrDefaultAsync(ct);
        if (accountId is null)
            throw new ApiProblemException(404, "noAccount", "Nobody with that address has a BLUFOR account. Ask them to sign up, then add them.");
        if (await db.FieldStaff.AnyAsync(s => s.FieldId == fieldId && s.AccountId == accountId, ct))
            throw new ApiProblemException(409, "alreadyStaff", "That person is already on the field's staff.");

        db.FieldStaff.Add(new FieldStaff { FieldId = fieldId, AccountId = accountId.Value, Role = FieldRole.Staff, AddedAt = clock.GetUtcNow() });
        await db.SaveChangesAsync(ct);
        return await ViewAsync(fieldId, ct);
    }

    public async Task RemoveStaffAsync(Guid fieldId, Guid accountId, CancellationToken ct)
    {
        await RequireAsync(fieldId, FieldRole.Owner, ct);
        FieldStaff row = await db.FieldStaff.FirstOrDefaultAsync(s => s.FieldId == fieldId && s.AccountId == accountId, ct)
            ?? throw new ApiProblemException(404, "noSuchStaff", "That person is not on the field's staff.");
        /* A field with no owner has nobody who can add staff or hand it on. Transfer first. */
        if (row.Role == FieldRole.Owner)
            throw new ApiProblemException(409, "cannotRemoveOwner", "Transfer ownership first, then remove yourself.");
        db.FieldStaff.Remove(row);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Hand the field to one of its staff. Owner only. The old owner stays on as staff.</summary>
    public async Task TransferOwnershipAsync(Guid fieldId, Guid toAccountId, CancellationToken ct)
    {
        await RequireAsync(fieldId, FieldRole.Owner, ct);
        FieldStaff current = await db.FieldStaff.FirstAsync(s => s.FieldId == fieldId && s.Role == FieldRole.Owner, ct);
        if (current.AccountId == toAccountId)
            throw new ApiProblemException(409, "alreadyOwner", "That person already owns this field.");
        FieldStaff next = await db.FieldStaff.FirstOrDefaultAsync(s => s.FieldId == fieldId && s.AccountId == toAccountId, ct)
            ?? throw new ApiProblemException(404, "noSuchStaff", "Add them to the field's staff first, then hand the field over.");

        /* BOTH ROWS IN ONE SAVE. IX_FieldStaff_OneOwner allows one owner per field, so two saves
         * would hit it halfway and leave the field with two owners or none. */
        current.Role = FieldRole.Staff;
        next.Role = FieldRole.Owner;
        await db.SaveChangesAsync(ct);
    }

    // ── Shared ────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The caller's role on the field, or a 404 when they have none (the same answer as a field that
    /// does not exist), or a 403 when it is below <paramref name="minimum"/>.
    /// </summary>
    public async Task<FieldRole> RequireAsync(Guid fieldId, FieldRole minimum, CancellationToken ct)
    {
        FieldRole? role = await db.FieldStaff
            .Where(s => s.FieldId == fieldId && s.AccountId == me.AccountId)
            .Select(s => (FieldRole?)s.Role)
            .FirstOrDefaultAsync(ct);
        if (role is null)
            throw new ApiProblemException(404, "noSuchField", "That field does not exist, or you are not on its staff.");
        if (role < minimum)
            throw new ApiProblemException(403, "forbidden", "Only the field's owner can do that.");
        return role.Value;
    }

    /// <summary>
    /// The events at this field, newest first. Counts only: the plans themselves stay with their own
    /// leaders. The two sides of one field event (#1088) are one line, as K00 lists an event; the line
    /// opens the first side the caller leads.
    /// </summary>
    private async Task<IReadOnlyList<FieldEventView>> EventsAsync(Guid fieldId, CancellationToken ct)
    {
        Guid accountId = me.AccountId;
        var plans = await db.FactionPlans.AsNoTracking()
            .Where(p => p.FieldId == fieldId)
            .Select(p => new
            {
                p.Id, p.FieldEventId, p.EventName, p.StartsOn, p.Status, p.Cap, p.CreatedAt,
                Players = p.Players.Count(x => x.Status == RosterStatus.OnTheSide || x.Status == RosterStatus.Offered),
                Mine = p.Staff.Any(s => s.AccountId == accountId),
            })
            .ToListAsync(ct);

        return plans
            .GroupBy(p => p.FieldEventId ?? p.Id)
            .Select(g =>
            {
                var sides = g.OrderBy(p => p.CreatedAt).ToList();
                var open = sides.FirstOrDefault(p => p.Mine) ?? sides[0];
                int? cap = sides.All(p => p.Cap is not null) ? sides.Sum(p => p.Cap) : null;
                return new FieldEventView(open.Id, open.EventName, open.StartsOn, StatusName(sides.Max(p => p.Status)),
                    sides.Sum(p => p.Players), cap, open.Mine, open.FieldEventId);
            })
            .OrderByDescending(e => e.StartsOn ?? DateOnly.MaxValue)
            .ToList();
    }

    private static FieldMapView? Map(Field f)
    {
        if (f.AoBoundaryGeoJson is null) return null;
        JsonElement boundary = JsonDocument.Parse(f.AoBoundaryGeoJson).RootElement.Clone();
        /* "AO, 6 points": the corners a person drew. GeoJSON closes a ring by repeating the first
         * point, so the last one is not a corner. */
        int points = 0;
        if (boundary.TryGetProperty("coordinates", out JsonElement rings) && rings.ValueKind == JsonValueKind.Array && rings.GetArrayLength() > 0)
            points = Math.Max(0, rings[0].GetArrayLength() - 1);
        return new FieldMapView(boundary, points, BasemapName(f.BasemapJson));
    }

    private static string BasemapName(string? json)
    {
        if (json is null) return "Satellite";
        try
        {
            using JsonDocument d = JsonDocument.Parse(json);
            if (d.RootElement.TryGetProperty("name", out JsonElement n) && n.GetString() is { Length: > 0 } name) return name;
        }
        catch (JsonException) { }
        return "Event map";
    }

    /// <summary>An absolute http(s) link, or null. A link only: nothing about it is ever recorded per player.</summary>
    internal static string? WaiverLink(string? value)
    {
        string? v = Problems.Optional(value, "waiverUrl", 500);
        if (v is null) return null;
        if (!v.Contains("://")) v = "https://" + v;
        if (!Uri.TryCreate(v, UriKind.Absolute, out Uri? u) || (u.Scheme != "https" && u.Scheme != "http") || v.Length > 500)
            throw new ApiProblemException(400, "badWaiverUrl", "Enter the waiver's web address, like cedarhill.example/waiver.");
        return v;
    }

    private static string RoleName(FieldRole r) => r == FieldRole.Owner ? "owner" : "staff";

    private static string StatusName(PlanStatus s) => s switch
    {
        PlanStatus.Draft => "draft",
        PlanStatus.Recruiting => "signUpOpen",
        PlanStatus.InTracking => "inTracking",
        _ => "ended",
    };
}
