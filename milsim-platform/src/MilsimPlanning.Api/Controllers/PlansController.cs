using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Plans;


namespace MilsimPlanning.Api.Controllers;

/// <summary>Faction plans (the root). Permissions are per plan, checked in <see cref="FactionPlanService"/>.</summary>
[ApiController]
[Route("api/plans")]
[Authorize]
public sealed class PlansController(FactionPlanService plans, PlanCreation creation) : ControllerBase
{
    /// <summary>My plans (O01): sides I lead, sides I help plan, sides I play in.</summary>
    [HttpGet]
    public Task<MyPlans> Mine(CancellationToken ct) => plans.ListMineAsync(ct);

    /// <summary>
    /// C02's create, with its co-leader invitations (#994). The reply header
    /// <c>X-CoLeaders-Invited</c> says how many went out; a refused address never blocks the plan.
    /// The MCP tool <c>create_faction_plan</c> calls the same <see cref="PlanCreation"/>.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<PlanDto>> Create(PlanFacts body, CancellationToken ct)
    {
        PlanCreated made = await creation.CreateAsync(body, ct);
        Response.Headers["X-CoLeaders-Invited"] = made.CoLeadersInvited.ToString();
        return CreatedAtAction(nameof(Get), new { planId = made.Plan.Id }, made.Plan);
    }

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
