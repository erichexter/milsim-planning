using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Notifications;
using MilsimPlanning.Api.Plans;
using MilsimPlanning.Api.Recruiting;
using MilsimPlanning.Import;

namespace MilsimPlanning.Api.Import;

/// <summary>
/// Writes an import to the roster (#1000). The preview half decides what WOULD happen; this half
/// does it.
/// </summary>
public sealed class ImportCommitService(
    AppDbContext db,
    IPlanAccess access,
    IActivityLog activity,
    TimeProvider clock,
    RecruitingService recruiting,
    INotificationQueue notifications,
    IConfiguration config,
    IHttpContextAccessor http,
    ConfirmedEmailGate confirmed,
    ICurrentUser me)
{
    /// <summary>
    /// The most addresses one import may email in a single commit.
    ///
    /// <para>A leader who ticks the box is asking for a mail-out to people who have not heard of
    /// us, and a ticket export is the biggest list they will ever hold. A cap means a wrong file or
    /// a wrong tick costs a few hundred emails rather than every row in it.
    ///
    /// <para>Above the cap the WHOLE COMMIT IS REFUSED and nothing is stored. This comment used
    /// to say the import still happened, and the code did save the rows before refusing, so the
    /// leader got an error for an import that had worked and would try it again.</para>
    /// </summary>
    public const int MaxInvitesPerImport = 500;

    /// <summary>
    /// The most addresses one ACCOUNT may email through imports in 24 hours (#1227, M11).
    ///
    /// <para>The per-import cap alone is no cap: a throw-away account can make a plan and import
    /// again. This counts across every plan the account staffs, so a new plan does not reset it.
    /// Two full imports fit in a day, which covers a real ticket export and its correction.</para>
    /// </summary>
    public const int MaxInvitesPerAccountPerDay = 1000;

    /// <summary>The activity action that counts mail-outs. Detail holds the number of addresses.</summary>
    private const string InvitedAction = "roster.invited";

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

    /// <param name="emailInvites">
    /// Send the side's link to every player this import ADDS with an address of their own. False
    /// unless the leader ticked the box on C03 or R04, which are both drawn unticked.
    /// </param>
    /// <param name="addAlreadyListed">
    /// Add a name even when it matches an open place already on the side (#1147, board C03d). FALSE
    /// unless the leader chose "Add them anyway". The default skips them, and the result names
    /// every name it skipped, so nothing is skipped silently.
    /// </param>
    public async Task<ImportResult> CommitAsync(Guid planId, ImportPreview preview, bool emailInvites,
        bool addAlreadyListed, CancellationToken ct)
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

        /* OPEN PLACES ALREADY ON THIS SIDE, read NOW from the roster. The preview's own list came
         * back from the browser and may be stale or edited; this is the list the skip obeys. Only
         * the places that existed BEFORE this import count: two "Sam Patel" lines in one paste are
         * the library's repeat rule, not this one. */
        Dictionary<string, string> openPlaces = addAlreadyListed
            ? []
            : await AlreadyOnList.OpenPlacesAsync(db, planId, now, ct);
        List<string> skipped = [];

        List<ClaimLink> links = [];
        List<string> addedAddresses = [];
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
                /* ALREADY ON THE LIST, and the leader did not say "Add them anyway". */
                if (openPlaces.TryGetValue(AlreadyOnList.Key(name), out string? listed))
                {
                    if (!skipped.Contains(listed)) skipped.Add(listed);
                    continue;
                }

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
            addedAddresses.Add(email);
            added++;
        }

        /* THE CAP IS CHECKED BEFORE ANYTHING IS SAVED, so nothing half-happens.
         *
         * It used to be checked inside InviteAsync, AFTER SaveChangesAsync. The leader got a 400
         * for an import that HAD actually happened, so the obvious next move was to try again,
         * and the second run told them every name was already there.
         *
         * Refusing the whole commit is the only answer a leader can act on: either untick the
         * box, or bring a smaller file. */
        /* A MAIL-OUT SENDS FROM OUR DOMAIN, so the sender must have proved their own address first
         * (#1227, M11). Staff access does not need a confirmed email and Tracking does not
         * confirm at sign-up, so without this a throw-away account mails 500 strangers.
         * Checked only when mail would really go out: an import with the box unticked, or one that
         * adds nobody, needs no confirmed address. */
        if (emailInvites && addedAddresses.Count > 0)
        {
            await confirmed.RequireAsync(ct);

            DateTimeOffset since = now.AddHours(-24);
            List<string?> recent = await db.PlanActivities.AsNoTracking()
                .Where(a => a.AccountId == me.AccountId && a.Action == InvitedAction && a.At > since)
                .Select(a => a.Detail)
                .ToListAsync(ct);
            int sentToday = recent.Sum(d => int.TryParse(d, out int n) ? n : 0);
            if (sentToday + addedAddresses.Count > MaxInvitesPerAccountPerDay)
            {
                throw new ApiProblemException(429, "dailyInviteLimit",
                    $"You have emailed {sentToday} people in the last day. The limit is "
                    + $"{MaxInvitesPerAccountPerDay}. Untick the box to import without email, "
                    + "or try again tomorrow.");
            }
        }

        if (emailInvites && addedAddresses.Count > MaxInvitesPerImport)
        {
            throw new ApiProblemException(400, "tooManyInvites",
                $"That would email {addedAddresses.Count} people. Untick the box to import "
                + "without email, or import a smaller file.");
        }

        /* In the plan's activity with the change, so staff can see who imported and how: "web", or
         * "AI assistant (token name)" when the MCP tool import_roster did it (#1016, #1018).
         *
         * BEFORE the save, not after. Record only ADDS the entity to the context; it does not
         * write. Called after SaveChangesAsync it stages a row nothing ever persists, so the
         * import succeeds and leaves no trace of who did it. */
        activity.Record(planId, "roster.imported",
            $"{added} added, {updated} updated, {places} places to claim"
            + (skipped.Count > 0 ? $", {skipped.Count} already on the list skipped" : string.Empty));

        if (emailInvites && addedAddresses.Count > 0)
            activity.Record(planId, InvitedAction, addedAddresses.Count.ToString());

        await db.SaveChangesAsync(ct);

        int emailed = emailInvites ? await InviteAsync(planId, addedAddresses, ct) : 0;

        /* The tokens are returned ONCE, here, and never stored. After this response nobody can
         * recover them, which is the point: the database holds hashes. */
        return new ImportResult(added, updated, places, links, emailed, skipped);
    }

    /// <summary>
    /// Mails the side's link to the people this import just added.
    ///
    /// <para>ONLY the rows that were ADDED, and only the ones with an address of their own. A row
    /// that updated somebody already on the side has had the link before, and a place to claim has
    /// no address to send to: its link is handed over by the leader. That is what makes the count
    /// on the box ("Email the 6 new players") the same number as the mail-out.</para>
    ///
    /// <para>Returns how many addresses were queued, which is what the screen reports back.</para>
    /// </summary>
    private async Task<int> InviteAsync(Guid planId, List<string> addresses, CancellationToken ct)
    {
        if (addresses.Count == 0) return 0;

        /* The link has to EXIST before it can be sent. A leader who imports before opening
         * recruiting would otherwise be told the mail went out with nothing in it to click. This is
         * the same call the Recruiting screen makes, and it is idempotent. */
        await recruiting.OpenLinkAsync(planId, ct);

        var plan = await db.FactionPlans.AsNoTracking()
            .Where(p => p.Id == planId)
            .Select(p => new { p.SideName, p.ShortName, p.EventName, p.JoinSlug })
            .FirstAsync(ct);

        if (plan.JoinSlug is null) return 0;

        await notifications.EnqueueAsync(new ImportInviteJob(
            plan.ShortName ?? plan.SideName,
            plan.EventName,
            PublicUrls.JoinPage(PublicBase(), plan.JoinSlug),
            addresses), ct);

        return addresses.Count;
    }

    /// <summary>
    /// Where this Planning lives, for a link somebody opens from their inbox.
    ///
    /// <para>Configuration wins, because an email outlives the request that made it and a link built
    /// from a proxied host header is a link to the proxy. The request is the fallback so a developer
    /// running this on a laptop still gets a link that works.</para>
    /// </summary>
    private string PublicBase()
    {
        string? configured = config["Planning:PublicBaseUrl"];
        if (!string.IsNullOrWhiteSpace(configured)) return configured.TrimEnd('/');

        HttpRequest? request = http.HttpContext?.Request;
        return request is null
            ? string.Empty
            : $"{request.Scheme}://{request.Host}{request.PathBase}".TrimEnd('/');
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

/// <summary>
/// <paramref name="Emailed"/> is 0 unless the leader ticked the box; see <see cref="ImportCommitService"/>.
/// <paramref name="Skipped"/> names the open places this import did not add again (#1147).
/// </summary>
public sealed record ImportResult(
    int Added, int Updated, int PlacesToClaim, IReadOnlyList<ClaimLink> Links, int Emailed,
    IReadOnlyList<string> Skipped);
