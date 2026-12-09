using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Import;
using MilsimPlanning.Import;

namespace MilsimPlanning.Api.Controllers;

/// <summary>
/// What a paste looks like on the wire.
///
/// <para><paramref name="Overrides"/> carries the column choices the leader made on the "Match
/// columns" screen, keyed by the column's position in the file. The browser sends the SAME text
/// back with them rather than the preview it already holds, because the rows a preview was built
/// from never leave this process: a ticket export carries card digits and billing addresses, and a
/// preview that could be replayed would have to hand them to the browser first.</para>
/// </summary>
public sealed record PasteRequest(string? Text, Dictionary<int, RosterField>? Overrides);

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
    /// <param name="overrides">
    /// The leader's column choices from "Match columns", as JSON: <c>{"4":"Callsign","9":"DoNotImport"}</c>.
    /// </param>
    /// <param name="allSides">
    /// True to import every row rather than only this side's. A ticket export holds both sides and is
    /// filtered by default (board C03); a roster file the leader picked FOR this side is not.
    /// </param>
    [HttpPost("preview")]
    [RequestSizeLimit(ImportService.MaxBytes + 64 * 1024)]
    public async Task<ImportPreview> PreviewFile(
        Guid planId, IFormFile? file, [FromForm] string? overrides, [FromQuery] bool allSides, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            throw new ApiProblemException(400, "noFile", "Choose a file, or paste the names instead.");

        await using Stream data = file.OpenReadStream();
        return await import.PreviewFileAsync(planId, data, file.FileName, ReadOverrides(overrides), allSides, ct);
    }

    /// <summary>Preview pasted names. Writes nothing.</summary>
    [HttpPost("preview-text")]
    [RequestSizeLimit(ImportService.MaxBytes + 64 * 1024)]
    public Task<ImportPreview> PreviewText(
        Guid planId, [FromBody] PasteRequest body, [FromQuery] bool allSides, CancellationToken ct) =>
        import.PreviewTextAsync(planId, body.Text ?? string.Empty, body.Overrides, allSides, ct);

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
    /// <param name="email">
    /// Send the side's link to the players this import adds. FALSE unless the leader ticked the box,
    /// which boards C03 and R04 both draw unticked: an import that mails 147 strangers because a
    /// default was true is not recoverable.
    /// </param>
    /// <param name="addAlreadyListed">
    /// "Add them anyway" on board C03d (#1147). FALSE by default, so a second paste of the same
    /// list adds nothing it already holds. Two people can share a name, so the leader can say yes.
    /// </param>
    [HttpPost("commit")]
    [RequestSizeLimit(ImportService.MaxBytes + 64 * 1024)]
    public async Task<ImportResult> Commit(
        Guid planId, [FromBody] ImportPreview preview, [FromQuery] bool email,
        [FromQuery] bool addAlreadyListed, CancellationToken ct) =>
        await commit.CommitAsync(planId, preview, email, addAlreadyListed, ct);

    /// <summary>
    /// Reads the overrides a multipart upload carries as a JSON field.
    ///
    /// A malformed value is REFUSED rather than ignored. Ignoring it would import the file with the
    /// engine's own guesses and tell the leader their correction was applied, which is the one
    /// outcome the "Match columns" screen exists to prevent.
    /// </summary>
    private static Dictionary<int, RosterField>? ReadOverrides(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<Dictionary<int, RosterField>>(json, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            throw new ApiProblemException(400, "badOverrides", "Those column choices could not be read. Try again.");
        }
    }
}
