using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Import;
using MilsimPlanning.Import;

namespace MilsimPlanning.Api.Controllers;

/// <summary>What a paste looks like on the wire.</summary>
public sealed record PasteRequest(string? Text);

/// <summary>
/// Roster import for a plan's staff (#1000): a preview that writes nothing, and later a commit.
///
/// <para>Separate from <c>RosterController</c>, which is the older CSV-only path. That one parses
/// its own file; this one uses <see cref="ImportEngine"/>, which also reads Excel, a Facebook
/// paste and a Google Forms export. Two importers means two places to enforce every rule, so the
/// old route goes when the UI moves to this one (#1001).</para>
/// </summary>
[ApiController]
[Route("api/plans/{planId:guid}/import")]
[Authorize]
public sealed class ImportController(ImportService import, ImportCommitService commit) : ControllerBase
{
    /// <summary>
    /// Preview an uploaded roster. Writes nothing.
    ///
    /// The size limit is the library's ceiling plus room for the multipart envelope. A request over
    /// it is refused by the framework before the body is read, which is the point: a 300 MB upload
    /// should not be buffered to find out it is too big.
    /// </summary>
    [HttpPost("preview")]
    [RequestSizeLimit(ImportService.MaxBytes + 64 * 1024)]
    public async Task<ImportPreview> PreviewFile(Guid planId, IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            throw new ApiProblemException(400, "noFile", "Choose a file, or paste the names instead.");

        await using Stream data = file.OpenReadStream();
        return await import.PreviewFileAsync(planId, data, file.FileName, ct);
    }

    /// <summary>Preview pasted names. Writes nothing.</summary>
    [HttpPost("preview-text")]
    [RequestSizeLimit(ImportService.MaxBytes + 64 * 1024)]
    public Task<ImportPreview> PreviewText(Guid planId, [FromBody] PasteRequest body, CancellationToken ct) =>
        import.PreviewTextAsync(planId, body.Text ?? string.Empty, ct);

    /// <summary>
    /// Write a previewed import to the roster.
    ///
    /// <para>The CLIENT sends the preview back. That is deliberate: the leader corrected the column
    /// mapping and dropped rows in the preview, and those corrections are the preview. Re-parsing
    /// the file here would throw them away.</para>
    ///
    /// <para>It is still validated. The service checks the caller's role on the plan, re-reads the
    /// roster to stay idempotent on an address, and drops every field the roster is not allowed to
    /// hold, whatever the body claims.</para>
    /// </summary>
    [HttpPost("commit")]
    [RequestSizeLimit(ImportService.MaxBytes + 64 * 1024)]
    public async Task<ImportResult> Commit(Guid planId, [FromBody] ImportPreview preview, CancellationToken ct) =>
        await commit.CommitAsync(planId, preview, ct);
}
