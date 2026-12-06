using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Import;

namespace MilsimPlanning.Api.Import;

/// <summary>
/// Wires <see cref="ImportEngine"/> to a plan (#1000).
///
/// <para>The library owns parsing and column matching. It knows a ticket export from a Facebook
/// paste, and which column is a callsign. It does not know anything about THIS plan, so the rules
/// that need the database stay here: which emails and callsigns are already taken, and which side
/// the rows must belong to.</para>
///
/// <para><b>Preview stores nothing.</b> That is not a convention, it is the point: somebody pastes
/// a list of other people's names and emails to see what would happen, and nothing they are still
/// deciding about should reach the database. The method has no write path at all, rather than a
/// write path it chooses not to take.</para>
/// </summary>
public sealed class ImportService(AppDbContext db, IPlanAccess access)
{
    /// <summary>
    /// Ten megabytes is the library's own ceiling, and far above a real roster: 5,000 players as a
    /// spreadsheet is under one. The limit is here to stop a mistake, not a roster.
    /// </summary>
    public const int MaxBytes = 10 * 1024 * 1024;

    /// <summary>Well above any field's roster, and low enough that a wrong file is refused quickly.</summary>
    public const int MaxRows = 50_000;

    private static readonly string[] AllowedExtensions = [".csv", ".tsv", ".txt", ".xlsx", ".xls"];

    /// <summary>What a preview reads from the plan: what is already taken, and which side to keep.</summary>
    private async Task<ImportOptions> OptionsAsync(Guid planId, CancellationToken ct)
    {
        var plan = await db.FactionPlans
            .AsNoTracking()
            .Where(p => p.Id == planId)
            .Select(p => new { p.SideName, p.ShortName })
            .FirstOrDefaultAsync(ct)
            ?? throw new ApiProblemException(404, "noSuchPlan", "That plan does not exist.");

        /* Addresses already on this side, for the library's duplicate check. Places to claim have
         * none, so they cannot collide with an imported row by address (#1000). They can still
         * collide by CALLSIGN, which is the list below. */
        List<string> emails = await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId && p.Email != null)
            .Select(p => p.Email!)
            .ToListAsync(ct);

        List<string> callsigns = await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId && p.Callsign != null)
            .Select(p => p.Callsign!)
            .ToListAsync(ct);

        return new ImportOptions
        {
            SideFilter = plan.ShortName,
            /* OfType<string>() rather than a cast: it drops the nulls instead of promising there
              * are none. A plan with no short name is ordinary, and the library must not be handed
              * a null synonym to match sides against. */
            SideSynonyms = new[] { plan.SideName, plan.ShortName }
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
            ExistingEmails = emails,
            ExistingCallsigns = callsigns,
            MaxBytes = MaxBytes,
            MaxRows = MaxRows,
        };
    }

    /// <summary>A preview from an uploaded file. Writes nothing.</summary>
    public async Task<ImportPreview> PreviewFileAsync(Guid planId, Stream data, string fileName, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        RefuseUnreadableFile(fileName);
        return ImportEngine.Parse(data, fileName, await OptionsAsync(planId, ct));
    }

    /// <summary>A preview from pasted text. Writes nothing.</summary>
    public async Task<ImportPreview> PreviewTextAsync(Guid planId, string text, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);

        if (string.IsNullOrWhiteSpace(text))
            throw new ApiProblemException(400, "nothingPasted", "Paste the list first.");

        /* The byte ceiling applies to a paste as well as a file. A paste arrives as a JSON string,
         * so the request size limit on the route is not the same number, and a browser will happily
         * send a very large one. */
        if (System.Text.Encoding.UTF8.GetByteCount(text) > MaxBytes)
            throw new ApiProblemException(413, "tooBig", $"That is over {MaxBytes / (1024 * 1024)} MB. Upload the file instead.");

        return ImportEngine.ParseText(text, "pasted.txt", await OptionsAsync(planId, ct));
    }

    /// <summary>
    /// Refuse a file the library cannot read, by name, before anything is parsed.
    ///
    /// A PDF roster or a .numbers export is the common mistake, and the library's answer to it is a
    /// fatal parse message that reads like a bug in the product. Naming the problem first is kinder
    /// and cheaper.
    /// </summary>
    private static void RefuseUnreadableFile(string fileName)
    {
        string ext = Path.GetExtension(fileName);
        if (!AllowedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
            throw new ApiProblemException(
                400,
                "unreadableFile",
                $"Planning cannot read {(string.IsNullOrEmpty(ext) ? "a file with no extension" : ext)}. " +
                $"Upload {string.Join(", ", AllowedExtensions)}, or paste the names instead.");
    }
}
