using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Fields;

namespace MilsimPlanning.Api.Controllers;

/// <summary>The field page, K00 (#1087). Access is checked in <see cref="FieldService"/>.</summary>
[ApiController]
[Route("api/fields")]
[Authorize]
public sealed class FieldsController(FieldService fields, FieldEventService events) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<MyField>> Mine(CancellationToken ct) => fields.MineAsync(ct);

    [HttpPost]
    public async Task<ActionResult<FieldView>> Create(NewField body, CancellationToken ct)
    {
        FieldView made = await fields.CreateAsync(body, ct);
        return CreatedAtAction(nameof(Get), new { fieldId = made.Id }, made);
    }

    [HttpGet("{fieldId:guid}")]
    public Task<FieldView> Get(Guid fieldId, CancellationToken ct) => fields.ViewAsync(fieldId, ct);

    /// <summary>Name, place, rules and the waiver link. Any staff member.</summary>
    [HttpPut("{fieldId:guid}")]
    public Task<FieldView> Update(Guid fieldId, FieldDetails body, CancellationToken ct) => fields.UpdateAsync(fieldId, body, ct);

    /// <summary>Keep the AO of an event the caller leads as the field's map.</summary>
    /// <para>The plan id is in the body, not the route: a <c>{planId}</c> route is a plan route, and
    /// this one belongs to the field. FieldTests walks it with the other field routes.</para>
    [HttpPut("{fieldId:guid}/map")]
    public Task<FieldView> MapFromPlan(Guid fieldId, FieldMapSource body, CancellationToken ct) =>
        fields.MapFromPlanAsync(fieldId, body.PlanId ?? throw new ApiProblemException(400, "noPlan", "Choose the event whose map to keep."), ct);

    /// <summary>K01 (#1088): last year's events the caller can copy. Any staff member.</summary>
    [HttpGet("{fieldId:guid}/events/sources")]
    public Task<IReadOnlyList<FieldEventSource>> EventSources(Guid fieldId, CancellationToken ct) => events.SourcesAsync(fieldId, ct);

    /// <summary>K01 (#1088): this year's event, copied or from the template. Sends no email.</summary>
    [HttpPost("{fieldId:guid}/events")]
    public async Task<ActionResult<FieldEventMade>> CreateEvent(Guid fieldId, NewFieldEvent body, CancellationToken ct) =>
        StatusCode(201, await events.CreateAsync(fieldId, body, ct));

    [HttpPost("{fieldId:guid}/staff")]
    public Task<FieldView> AddStaff(Guid fieldId, AddFieldStaff body, CancellationToken ct) => fields.AddStaffAsync(fieldId, body, ct);

    [HttpDelete("{fieldId:guid}/staff/{accountId:guid}")]
    public async Task<IActionResult> RemoveStaff(Guid fieldId, Guid accountId, CancellationToken ct)
    {
        await fields.RemoveStaffAsync(fieldId, accountId, ct);
        return NoContent();
    }

    /// <summary>Hand the field over. Owner only.</summary>
    [HttpPost("{fieldId:guid}/staff/{accountId:guid}/ownership")]
    public async Task<IActionResult> Transfer(Guid fieldId, Guid accountId, CancellationToken ct)
    {
        await fields.TransferOwnershipAsync(fieldId, accountId, ct);
        return NoContent();
    }
}
