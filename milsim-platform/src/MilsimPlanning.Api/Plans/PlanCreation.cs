using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Staff;

namespace MilsimPlanning.Api.Plans;

/// <summary>A plan just made, and how many co-leader invitations went out with it.</summary>
public sealed record PlanCreated(PlanDto Plan, int CoLeadersInvited);

/// <summary>
/// Plan my side, the create step (C02, #994): the plan, then the co-leader invitations typed on C02.
///
/// <para><b>ONE PLACE FOR THE WEB AND THE ASSISTANT.</b> This lived in the controller. The MCP tool
/// <c>create_faction_plan</c> (#1017) must behave exactly like the wizard, so the loop moved here and
/// both call it. Two copies would drift on the one rule that matters most here: a refused address
/// never costs the leader the plan.</para>
/// </summary>
public sealed class PlanCreation(FactionPlanService plans, StaffService staff)
{
    /// <summary>
    /// How many invitations one create may send. A ceiling, so a pasted list cannot turn a single
    /// form submit into a hundred emails from this account.
    /// </summary>
    public const int MaxCoLeaderInvites = 10;

    /// <summary>The addresses a create would invite: trimmed, lower case, no repeats, at most the ceiling.</summary>
    public static IReadOnlyList<string> InviteList(IReadOnlyList<string>? emails) =>
        (emails ?? [])
            .Select(e => (e ?? "").Trim().ToLowerInvariant())
            .Where(e => e.Length > 0)
            .Distinct()
            .Take(MaxCoLeaderInvites)
            .ToList();

    public async Task<PlanCreated> CreateAsync(PlanFacts facts, CancellationToken ct)
    {
        PlanDto dto = await plans.CreateAsync(facts, ct);

        /* NOTHING BLOCKS ON THE INVITATIONS. The plan is already made and already theirs. A typed
         * address that is refused must not lose them the plan they just finished, so each one is
         * tried on its own and a failure is skipped. The reply says how many went out. */
        int invited = 0;
        foreach (string email in InviteList(facts.CoLeaderEmails))
        {
            try
            {
                // Count only mail that left. The reply says "invited", and nobody was invited by a failed send (#1225).
                InviteMade made = await staff.InviteAsync(dto.Id, email, ct);
                if (made.EmailSent) invited++;
            }
            catch (ApiProblemException)
            {
                // A bad address, or somebody already on the side. Neither is worth losing the plan.
            }
        }
        return new PlanCreated(dto, invited);
    }
}
