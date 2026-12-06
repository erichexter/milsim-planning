using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Plans;

using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Staff;

namespace MilsimPlanning.Api.Controllers;

/// <summary>Faction plans (the root). Permissions are per plan, checked in <see cref="FactionPlanService"/>.</summary>
[ApiController]
[Route("api/plans")]
[Authorize]
public sealed class PlansController(FactionPlanService plans, StaffService staff) : ControllerBase
{
    /// <summary>My plans (O01): sides I lead, sides I help plan, sides I play in.</summary>
    [HttpGet]
    public Task<MyPlans> Mine(CancellationToken ct) => plans.ListMineAsync(ct);

    [HttpPost]
    public async Task<ActionResult<PlanDto>> Create(PlanFacts body, CancellationToken ct)
    {
        PlanDto dto = await plans.CreateAsync(body, ct);

        /* C02 collects co-leader addresses while the leader is already thinking about them, and
         * sends the #1010 invitations here.
         *
         * NOTHING BLOCKS ON THEM. The plan is already made and already theirs. A typed address
         * that is refused must not lose them the plan they just finished, so each one is tried on
         * its own and a failure is skipped. The reply says how many went out, and C02 can tell
         * them the rest did not. */
        int invited = 0;
        foreach (string email in (body.CoLeaderEmails ?? []).Take(MaxCoLeaderInvitesOnCreate))
        {
            try
            {
                await staff.InviteAsync(dto.Id, email, ct);
                invited++;
            }
            catch (ApiProblemException)
            {
                // A bad address, or somebody already on the side. Neither is worth losing the plan.
            }
        }

        Response.Headers["X-CoLeaders-Invited"] = invited.ToString();
        return CreatedAtAction(nameof(Get), new { planId = dto.Id }, dto);
    }

    /// <summary>
    /// How many invitations one create may send. A ceiling, so a pasted list cannot turn a single
    /// form submit into a hundred emails from this account.
    /// </summary>
    private const int MaxCoLeaderInvitesOnCreate = 10;

    [HttpGet("{planId:guid}")]
    public Task<PlanDto> Get(Guid planId, CancellationToken ct) => plans.GetAsync(planId, ct);

    [HttpPut("{planId:guid}")]
    public Task<PlanDto> Update(Guid planId, PlanFacts body, CancellationToken ct) => plans.UpdateAsync(planId, body, ct);

    /// <summary>Copy from a past plan (C06). The caller owns the copy.</summary>
    [HttpPost("{planId:guid}/copy")]
    public async Task<ActionResult<PlanDto>> Copy(Guid planId, DuplicatePlanRequest body, CancellationToken ct)
    {
        PlanDto dto = await plans.DuplicateAsync(planId, body, ct);
        return CreatedAtAction(nameof(Get), new { planId = dto.Id }, dto);
    }

}
