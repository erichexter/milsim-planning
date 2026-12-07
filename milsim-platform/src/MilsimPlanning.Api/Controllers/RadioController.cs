using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Radio;

namespace MilsimPlanning.Api.Controllers;

/// <summary>Radio nets, board CM2 (#1032). Permissions in <see cref="RadioService"/>.</summary>
[ApiController]
[Route("api/plans/{planId:guid}/radio")]
[Authorize]
public sealed class RadioController(RadioService radio) : ControllerBase
{
    [HttpGet]
    public Task<RadioView> Get(Guid planId, CancellationToken ct) => radio.ViewAsync(planId, ct);

    [HttpPost("nets")]
    public Task<RadioView> Add(Guid planId, NetRequest body, CancellationToken ct) => radio.AddNetAsync(planId, body, ct);

    [HttpPut("nets/{netId:guid}")]
    public Task<RadioView> Update(Guid planId, Guid netId, NetRequest body, CancellationToken ct) =>
        radio.UpdateNetAsync(planId, netId, body, ct);

    [HttpDelete("nets/{netId:guid}")]
    public Task<RadioView> Remove(Guid planId, Guid netId, CancellationToken ct) => radio.RemoveNetAsync(planId, netId, ct);

    [HttpPut("settings")]
    public Task<RadioView> Settings(Guid planId, RadioSettingsRequest body, CancellationToken ct) =>
        radio.SettingsAsync(planId, body, ct);

    /// <summary>The nets this reader can see, as a CHIRP CSV.</summary>
    [HttpGet("chirp.csv")]
    public async Task<IActionResult> Chirp(Guid planId, CancellationToken ct) =>
        File(Encoding.UTF8.GetBytes(await radio.ChirpAsync(planId, ct)), "text/csv", "radio-nets-chirp.csv");
}
