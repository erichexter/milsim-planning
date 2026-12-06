using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Email;

namespace MilsimPlanning.Api.Controllers;

/// <summary>
/// Development only: what the dev outbox would have sent, newest first, for one address. Lets a local
/// run and the Playwright smoke test read a confirmation code. Answers 404 unless the app runs in
/// Development with <c>Dev:Outbox=true</c>, and the dev outbox is never registered in Production.
/// </summary>
[ApiController]
[Route("api/dev/outbox")]
[AllowAnonymous]
public sealed class DevOutboxController(IWebHostEnvironment env, IConfiguration config) : ControllerBase
{
    [HttpGet]
    public IActionResult Get([FromQuery] string to)
    {
        if (!env.IsDevelopment() || !config.GetValue<bool>("Dev:Outbox")) return NotFound();
        var mails = DevOutboxEmailService.Messages
            .Where(m => string.Equals(m.Email.To, to, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(m => m.At)
            .Take(10)
            .Select(m => new { at = m.At, subject = m.Email.Subject, text = m.Email.Text });
        return Ok(mails);
    }
}
