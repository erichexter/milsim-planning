using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Import;

namespace MilsimPlanning.Api.Import;

/// <summary>
/// Which names in an import are already waiting on the side as open places (#1147, board C03d).
///
/// <para>A leader pastes the same Going list twice, by accident or because two names were added
/// to the end. Before this, every name from the first paste appeared twice, with no word.</para>
///
/// <para><b>THE IMPORT DOES NOT DECIDE ALONE.</b> Two real people can share a name. So the preview
/// lists the matches and the leader picks "Skip these" (the default) or "Add them anyway". Never
/// skip silently, never add silently.</para>
///
/// <para>The preview and the commit both use THIS class, so the names the leader was shown are the
/// names the commit skips. If each had its own rule, a leader could approve one list and get
/// another.</para>
/// </summary>
public static class AlreadyOnList
{
    /// <summary>
    /// The board's matching rule: trim the ends, fold the case. Nothing more. Folding spaces or
    /// accents would match two names a leader can tell apart, and the skip is the default.
    /// </summary>
    public static string Key(string name) => name.Trim().ToUpperInvariant();

    /// <summary>
    /// Every OPEN place on this side, by match key.
    ///
    /// <para>OPEN is what C03b's list calls "Open": no address, not claimed, not withdrawn, not
    /// expired. A claimed place is a person, and a new place with their name is a different person
    /// or a mistake the leader can see. A withdrawn or expired place is closed, so a leader who
    /// pastes that name again means a new place. Another side's places are another roster.</para>
    /// </summary>
    public static async Task<Dictionary<string, string>> OpenPlacesAsync(
        AppDbContext db, Guid planId, DateTimeOffset now, CancellationToken ct)
    {
        List<string> names = await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId
                        && p.Email == null
                        && p.ClaimTokenHash != null
                        && p.ClaimedAt == null
                        && p.ClaimRevokedAt == null
                        && p.ClaimTokenExpiresAt > now)
            .Select(p => p.Name)
            .ToListAsync(ct);
        /* Key to the place's own name, so the warning shows the name as it is on the list. A
         * leader who pasted "sam patel" looks for "Sam Patel" on C03b. */
        return names
            .GroupBy(Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
    }

    /// <summary>
    /// Is this row one the check applies to?
    ///
    /// <para>ONLY A ROW THAT WOULD BECOME A PLACE. A row with an address is a person with a way to
    /// reach them. If their name matches an open place, they are most likely the person that place
    /// is waiting for. Skipping them by default would throw away the address, which is worse than
    /// the duplicate this check exists to stop.</para>
    /// </summary>
    public static bool Applies(PlayerRow row) =>
        row.IsPlaceToClaim && !string.IsNullOrWhiteSpace(row.Name);

    /// <summary>The open places that rows in <paramref name="preview"/> match, once each, as the list names them.</summary>
    public static IReadOnlyList<string> Find(ImportPreview preview, IReadOnlyDictionary<string, string> open) =>
        preview.Players
            .Where(Applies)
            .Select(r => Key(r.Name!))
            .Distinct(StringComparer.Ordinal)
            .Where(open.ContainsKey)
            .Select(k => open[k])
            .ToList();
}
