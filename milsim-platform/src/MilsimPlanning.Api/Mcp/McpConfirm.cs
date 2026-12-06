using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;

namespace MilsimPlanning.Api.Mcp;

/// <summary>What a tool hands back with its preview: the token, and how long the person has.</summary>
public sealed record ConfirmTicket(string ConfirmToken, DateTimeOffset ExpiresAt);

/// <summary>
/// The preview-and-confirm step (#1016, BUILD-PLAN 3.3). Any tool that emails people, sends to
/// Tracking or changes who has access is two calls:
///
///   1. Called without a confirm token, it changes nothing. It returns what WOULD happen and a
///      confirm token (<see cref="IssueAsync"/>).
///   2. Called again with the token and the SAME arguments, it does it (<see cref="RedeemAsync"/>).
///
/// <para>The token is refused when it belongs to another account, another tool or another plan;
/// when any argument changed; when ten minutes passed; when it was used already; or when the plan
/// changed since the preview. The last one matters most: the person said yes to the preview they
/// read, and a co-leader's edit in the meantime can make that preview wrong.</para>
///
/// <para><b>ONLY THE PERSON CAN SAY YES, BUT THE ASSISTANT CARRIES THE TOKEN.</b> The token goes back
/// to the assistant, which shows the preview and calls again. So this step does not stop an assistant
/// that ignores its person; it stops one that acts on stale or changed facts, and it puts every
/// consequential change through a preview that the person had the chance to read. Things the person
/// must do themselves (confirm an email, accept a role, make tokens) are refused to every token.</para>
/// </summary>
public sealed class McpConfirm(AppDbContext db, ICurrentUser me, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    /// <summary>Records a preview and returns the token that confirms it. Writes only the confirmation row.</summary>
    public async Task<ConfirmTicket> IssueAsync(string tool, Guid? planId, object arguments, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        string token = "cfm_" + TokenCredential.New();
        var row = new McpConfirmation
        {
            TokenHash = TokenCredential.Hash(token),
            AccountId = me.AccountId,
            Tool = tool,
            FactionPlanId = planId,
            ArgumentsHash = HashArguments(arguments),
            PlanStamp = await PlanStampAsync(planId, ct),
            CreatedAt = now,
            ExpiresAt = now + McpConfirmation.Lifetime,
        };
        db.McpConfirmations.Add(row);
        await db.SaveChangesAsync(ct);
        return new ConfirmTicket(token, row.ExpiresAt);
    }

    /// <summary>
    /// Checks the token against this call and spends it. Throws <see cref="ApiProblemException"/> with
    /// a reason the assistant can act on; returns only when the change may go ahead.
    /// </summary>
    public async Task RedeemAsync(string? token, string tool, Guid? planId, object arguments, CancellationToken ct)
    {
        string hash = TokenCredential.Hash((token ?? "").Trim());
        McpConfirmation? row = await db.McpConfirmations.AsNoTracking().FirstOrDefaultAsync(c => c.TokenHash == hash, ct);

        /* Another account's token is answered exactly like a made-up one: it says nothing about
         * whether that token exists. */
        if (row is null || row.AccountId != me.AccountId)
            throw new ApiProblemException(400, "confirmInvalid", "That confirm token is not valid. Call the tool without it to get a new preview.");

        if (row.Tool != tool || row.FactionPlanId != planId || row.ArgumentsHash != HashArguments(arguments))
            throw new ApiProblemException(400, "confirmMismatch",
                "That confirm token is for a different request. Confirm exactly what was previewed, or ask for a new preview.");

        if (row.UsedAt is not null)
            throw new ApiProblemException(409, "confirmUsed", "That confirm token was already used. Ask for a new preview.");

        DateTimeOffset now = clock.GetUtcNow();
        if (row.ExpiresAt <= now)
            throw new ApiProblemException(410, "confirmExpired", "That confirm token expired. Ask for a new preview and confirm within ten minutes.");

        if (row.PlanStamp != await PlanStampAsync(planId, ct))
            throw new ApiProblemException(409, "planChanged",
                "The plan changed after the preview, so the preview may be wrong. Ask for a new preview.");

        /* SPEND IT ATOMICALLY. Two calls racing with one token both pass every check above; only one
         * of them can move UsedAt from null, and the other is refused here. */
        int spent = await db.McpConfirmations
            .Where(c => c.Id == row.Id && c.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.UsedAt, now), ct);
        if (spent == 0)
            throw new ApiProblemException(409, "confirmUsed", "That confirm token was already used. Ask for a new preview.");
    }

    /// <summary>
    /// A fingerprint of everything on the plan that a preview could depend on.
    ///
    /// <para>The facts' own timestamp, plus counts and the newest entry of the tables that change when
    /// the plan does: the activity log (every service records its changes there), the roster, the
    /// staff and the open invitations. The roster count is in it on its own because an import
    /// changes the roster without touching the facts.</para>
    ///
    /// <para>It is deliberately coarse. A false "changed" costs the assistant one more preview; a
    /// missed change lets somebody confirm a preview that is no longer true.</para>
    /// </summary>
    public async Task<string> PlanStampAsync(Guid? planId, CancellationToken ct)
    {
        if (planId is not { } id) return "none";
        var state = await db.FactionPlans.AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new
            {
                p.UpdatedAt,
                Activity = db.PlanActivities.Count(a => a.FactionPlanId == id),
                LastActivity = db.PlanActivities.Where(a => a.FactionPlanId == id).Max(a => (DateTimeOffset?)a.At),
                Players = db.EventPlayers.Count(e => e.FactionPlanId == id),
                Staff = db.FactionStaff.Count(s => s.FactionPlanId == id),
                Invites = db.StaffInvites.Count(i => i.FactionPlanId == id),
            })
            .FirstOrDefaultAsync(ct);
        if (state is null) return "missing";
        string text = $"{state.UpdatedAt.UtcTicks}|{state.Activity}|{state.LastActivity?.UtcTicks}|{state.Players}|{state.Staff}|{state.Invites}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>The arguments as JSON, hashed. Both calls serialize the same record type, so the same input gives the same hash.</summary>
    public static string HashArguments(object arguments) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(arguments, arguments.GetType(), Json))));
}
