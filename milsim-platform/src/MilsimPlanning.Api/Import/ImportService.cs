using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Import;
using MilsimPlanning.Import.Rules;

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
public sealed class ImportService(AppDbContext db, IPlanAccess access, TimeProvider clock)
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
    /// <param name="allSides">
    /// True to keep every row. A ticket export holds both sides and is filtered down to ours (board
    /// C03). A file the leader picked FOR this side is not: its "team" column names a club, not a
    /// side, and filtering on it matches nothing and quietly imports an empty roster.
    /// </param>
    private async Task<ImportOptions> OptionsAsync(Guid planId, bool allSides, CancellationToken ct)
    {
        var plan = await db.FactionPlans
            .AsNoTracking()
            .Where(p => p.Id == planId)
            .Select(p => new { p.SideName, p.ShortName, p.OpforName, p.FieldEventId })
            .FirstOrDefaultAsync(ct)
            ?? throw new ApiProblemException(404, "noSuchPlan", "That plan does not exist.");

        /* Addresses already on this side, for the library's duplicate check. Places to claim have
         * none, so they cannot collide with an imported row by address (#1000). They can still
         * collide by CALLSIGN, which is the list below. */
        List<string> emails = await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId && p.Email != null)
            .Select(p => p.Email!)
            .ToListAsync(ct);

        var held = await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId && p.Callsign != null)
            .Select(p => new { p.Callsign, p.Email })
            .ToListAsync(ct);

        List<string> callsigns = held.Select(p => p.Callsign!).ToList();

        /* WHO HOLDS EACH ONE. A re-import brings the same people back with the same callsigns, and
         * without an owner every returning player is told their own callsign is taken. */
        Dictionary<string, string> owners = held
            .Where(p => p.Email is not null)
            .GroupBy(p => p.Callsign!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Email!, StringComparer.OrdinalIgnoreCase);

        return new ImportOptions
        {
            /* A plan with no short name is ordinary (#1227, M1). Falling back to the side name keeps the
             * filter on, so a ticket export for two sides never lands whole on one roster. */
            SideFilter = allSides ? null : string.IsNullOrWhiteSpace(plan.ShortName) ? plan.SideName : plan.ShortName,
            /* OfType<string>() rather than a cast: it drops the nulls instead of promising there
              * are none. A plan with no short name is ordinary, and the library must not be handed
              * a null synonym to match sides against. */
            SideSynonyms = new[] { plan.SideName, plan.ShortName, PlaysAs(plan.SideName, plan.ShortName, plan.OpforName, plan.FieldEventId is not null) }
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
            ExistingEmails = emails,
            ExistingCallsigns = callsigns,
            CallsignOwners = owners,
            MaxBytes = MaxBytes,
            MaxRows = MaxRows,
        };
    }

    /// <summary>
    /// Which known side this plan plays as, "BLUFOR" or "OPFOR", so a ticket export's Team column can
    /// say that instead of the side's own name (#1374). Null when nothing says which.
    ///
    /// <para>A promoter's export says BLUFOR and OPFOR. The leader's side is "Wolf Acceptance Side",
    /// short name "WAS". Matching on the side's names only kept 0 of 300 rows, and "Change" then put
    /// the other side's 136 players on this roster.</para>
    ///
    /// <list type="number">
    /// <item>The side's own name, when it is a known side: a path B side called "OPFOR" is OPFOR.</item>
    /// <item>Else the opposite of the opponent's name: a side that plays against "BLUFOR" is OPFOR.
    /// Default plans play against "OPFOR", so this makes them BLUFOR.</item>
    /// <item>Else, a plan of its own (path A) is BLUFOR: C02 says "Your side (BLUFOR)". A field event's
    /// side (path B) is not guessed. The field makes both sides, so a guess is wrong for one of them.</item>
    /// </list>
    /// </summary>
    internal static string? PlaysAs(string sideName, string? shortName, string? opponentName, bool atFieldEvent) =>
        SideMatcher.KnownSideOf(sideName)
        ?? SideMatcher.KnownSideOf(shortName)
        ?? SideMatcher.OppositeOf(SideMatcher.KnownSideOf(opponentName))
        ?? (atFieldEvent ? null : "BLUFOR");

    /// <summary>A preview from an uploaded file. Writes nothing.</summary>
    public async Task<ImportPreview> PreviewFileAsync(Guid planId, Stream data, string fileName,
        IReadOnlyDictionary<int, RosterField>? overrides, bool allSides, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        RefuseUnreadableFile(fileName);
        return await MarkAlreadyOnListAsync(planId,
            WithOverrides(ImportEngine.Parse(data, fileName, await OptionsAsync(planId, allSides, ct)), overrides), ct);
    }

    /// <summary>A preview from pasted text. Writes nothing.</summary>
    public async Task<ImportPreview> PreviewTextAsync(Guid planId, string text,
        IReadOnlyDictionary<int, RosterField>? overrides, bool allSides, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);

        if (string.IsNullOrWhiteSpace(text))
            throw new ApiProblemException(400, "nothingPasted", "Paste the list first.");

        /* The byte ceiling applies to a paste as well as a file. A paste arrives as a JSON string,
         * so the request size limit on the route is not the same number, and a browser will happily
         * send a very large one. */
        if (System.Text.Encoding.UTF8.GetByteCount(text) > MaxBytes)
            throw new ApiProblemException(413, "tooBig", $"That is over {MaxBytes / (1024 * 1024)} MB. Upload the file instead.");

        /* A PASTE IS NEVER SIDE-FILTERED, whatever the caller asked for.
         *
         * A pasted list has no side column. The reader synthesises a Team one, and a single line
         * like "Going · Bravo-6 Airsoft" puts a club name in it. That is enough to make the filter
         * look possible, so every row is compared against "Raven", every row fails, and the leader
         * gets an empty import: 222 lines in, 0 names out, with the only hint a filter line nobody
         * asked for. The library already guards the case where the column is entirely empty; one
         * value is all it takes to get past that guard.
         *
         * A leader pasting their own group's names is not sorting two sides apart. The side filter
         * belongs to a ticket export, which really does hold both. */
        return await MarkAlreadyOnListAsync(planId, WithOverrides(
            ImportEngine.ParseText(text, "pasted.txt", await OptionsAsync(planId, allSides: true, ct)), overrides), ct);
    }

    /// <summary>
    /// Names in the preview that are already open places on this side (#1147, board C03d).
    ///
    /// <para>AFTER the overrides, not before. A leader who changes a column on "Match columns"
    /// changes which rows are names, so the list has to come from the rows they will import.</para>
    /// </summary>
    private async Task<ImportPreview> MarkAlreadyOnListAsync(Guid planId, ImportPreview preview, CancellationToken ct)
    {
        if (preview.IsFatal) return preview;
        var open = await AlreadyOnList.OpenPlacesAsync(db, planId, clock.GetUtcNow(), ct);
        return preview with { AlreadyOnList = AlreadyOnList.Find(preview, open) };
    }

    /// <summary>
    /// Applies the leader's column choices from "Match columns" (board R03).
    ///
    /// <para>The preview is REBUILT by the library rather than patched here, so the counts, the
    /// merged repeats and the row numbers on the next screen are the ones the corrected mapping
    /// really produces. A locked column is still refused by the library, whatever was asked
    /// for.</para>
    /// </summary>
    private static ImportPreview WithOverrides(ImportPreview preview, IReadOnlyDictionary<int, RosterField>? overrides)
    {
        if (overrides is null || overrides.Count == 0) return preview;
        return ImportEngine.Apply(preview, new MappingOverrides { ByIndex = overrides.ToDictionary() });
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
