using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Plans;
using MilsimPlanning.Import;

namespace MilsimPlanning.Api.Import;

/// <summary>
/// Writes an import to the roster (#1000). The preview half decides what WOULD happen; this half
/// does it.
/// </summary>
public sealed class ImportCommitService(AppDbContext db, IPlanAccess access, IActivityLog activity, TimeProvider clock)
{
    /// <summary>
    /// THE FIELDS A ROSTER IS ALLOWED TO HOLD, and the reason this is a list rather than a habit.
    ///
    /// <para>The privacy draft (site-factory#42) tells people that a roster holds a name, an email
    /// address, a callsign, a team, a role and a unit, and nothing else. A ticket export carries
    /// more than that: a phone number, the buyer's address, a ticket number, a Discord name. The
    /// import library parses them because a leader needs them to MATCH rows, and then they must be
    /// dropped.</para>
    ///
    /// <para>A new persisted field is a policy change first. If a field belongs on the roster,
    /// change the privacy page and this list together, in that order.</para>
    /// </summary>
    public static readonly string[] PersistedFields =
        ["Name", "Email", "Callsign", "TeamAffiliation", "UnitRole", "SquadId", "PlatoonId"];

    public async Task<ImportResult> CommitAsync(Guid planId, ImportPreview preview, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);

        if (preview.IsFatal)
            throw new ApiProblemException(400, "previewFailed", preview.FatalMessage!);

        DateTimeOffset now = clock.GetUtcNow();

        /* Addresses already on this side. A repeat import is the normal case: a leader exports the
         * ticket list again after more sales, and the same people come back. */
        Dictionary<string, EventPlayer> byEmail = await db.EventPlayers
            .Where(p => p.FactionPlanId == planId && p.Email != null)
            .ToDictionaryAsync(p => p.Email!, StringComparer.OrdinalIgnoreCase, ct);

        List<ClaimLink> links = [];
        int added = 0, updated = 0, places = 0;

        foreach (PlayerRow row in preview.Players)
        {
            string? name = Trim(row.Name);
            if (name is null) continue;   // a row with no name is not a person

            string? email = Normalize(row.Email);

            /* THE LIBRARY DECIDES, not this method. PlayerRow.IsPlaceToClaim is the same rule as
             * "no address", and the preview already showed the leader a count based on it. If the
             * two were written separately they could drift, and then a commit would not match the
             * preview the leader approved. */
            if (row.IsPlaceToClaim || email is null)
            {
                /* `email is null` is the same condition stated twice, and it stays: the library's
                 * rule is the one that matters, and this makes the address below provably present
                 * instead of asserted with `!`. If the two ever disagree, a row becomes a place to
                 * claim, which is recoverable. The other way round inserts a row with no address
                 * and no link, which nobody can reach. */
                /* NO ADDRESS, so this becomes a place to claim. The leader gets a link to send, and
                 * the person who opens it takes the place. */
                string token = EventPlayerClaim.NewToken();
                EventPlayer place = new()
                {
                    FactionPlanId = planId,
                    Email = null,
                    Name = name,
                    Callsign = Trim(row.Callsign),
                    TeamAffiliation = Trim(row.Team),
                    ClaimTokenHash = EventPlayerClaim.Hash(token),
                    ClaimTokenExpiresAt = now + EventPlayerClaim.Lifetime,
                    ImportSource = SourceLabel(preview.SourceKind),
                };
                db.EventPlayers.Add(place);
                links.Add(new ClaimLink(name, token));
                places++;
                continue;
            }

            if (byEmail.TryGetValue(email, out EventPlayer? existing))
            {
                /* IDEMPOTENT on (plan, email). Running the same import twice must not duplicate a
                 * person, and must not undo a leader's own edits with blanks from the file. */
                existing.Callsign = Trim(row.Callsign) ?? existing.Callsign;
                existing.TeamAffiliation = Trim(row.Team) ?? existing.TeamAffiliation;
                updated++;
                continue;
            }

            EventPlayer player = new()
            {
                FactionPlanId = planId,
                Email = email,
                Name = name,
                Callsign = Trim(row.Callsign),
                TeamAffiliation = Trim(row.Team),
            };
            db.EventPlayers.Add(player);
            byEmail[email] = player;
            added++;
        }

        /* In the plan's activity with the change, so staff can see who imported and how: "web", or
         * "AI assistant (token name)" when the MCP tool import_roster did it (#1016, #1018). */
        activity.Record(planId, "roster.imported", $"{added} added, {updated} updated, {places} places to claim");
        await db.SaveChangesAsync(ct);

        /* The tokens are returned ONCE, here, and never stored. After this response nobody can
         * recover them, which is the point: the database holds hashes. */
        return new ImportResult(added, updated, places, links);
    }

    /// <summary>
    /// What C03b's FROM column says. A leader who pasted a Going list and then a group text cannot
    /// tell the two apart a week later, and "who have I already asked" is the question it answers.
    /// </summary>
    private static string SourceLabel(ImportSourceKind kind) => kind switch
    {
        ImportSourceKind.TicketExport => "Ticket export",
        ImportSourceKind.GoogleForm => "Google Form",
        ImportSourceKind.PastedNames => "Pasted names",
        ImportSourceKind.DelimitedText => "Spreadsheet",
        _ => "Import",
    };

    private static string? Trim(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string? Normalize(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToLowerInvariant();
}

/// <summary>A claim link to hand to one person. The token appears here and nowhere else.</summary>
public sealed record ClaimLink(string Name, string Token);

public sealed record ImportResult(int Added, int Updated, int PlacesToClaim, IReadOnlyList<ClaimLink> Links);
