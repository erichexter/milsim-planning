using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Import;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Notifications;
using MilsimPlanning.Api.Plans;

namespace MilsimPlanning.Api.Recruiting;

/// <summary>
/// The recruiting link, the cap and the waitlist (#1003, board E04).
///
/// <para>The board's footer is the rule this whole class follows: "Imports and link joins are one
/// list: the same email is one player." A join never makes a second row for an address that is
/// already on the side.</para>
/// </summary>
public sealed class RecruitingService(
    AppDbContext db, IPlanAccess access, ConfirmedEmailGate gate, ICurrentUser me,
    IActivityLog activity, TimeProvider clock, INotificationQueue notifications, IConfiguration config,
    ILogger<RecruitingService> log)
{
    /// <summary>
    /// How long a held place lasts. The board: "An offer lasts 48 hours, or until the link closes
    /// or Raven is sent to Tracking, whichever is sooner."
    /// </summary>
    public static readonly TimeSpan OfferLifetime = TimeSpan.FromHours(48);

    // ── The leader's side ─────────────────────────────────────────────────────────────────────

    /// <summary>Everything the Recruiting page shows.</summary>
    public async Task<RecruitingView> ViewAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        await SettleOffersAsync(planId, ct);
        FactionPlan plan = await PlanAsync(planId, ct);

        /* PEOPLE, NOT NAMES. An unclaimed place has no address, so nobody is behind it yet, and
         * it is counted below as a place to claim. Grouping every row by status counted it twice:
         * once here as somebody on the side, once as a place. The board reads "164 on Raven, 17
         * places to claim" as two different things, and the roster screen already excludes
         * places, so this one number disagreed with it about how big the side is. */
        var counts = await db.EventPlayers
            .Where(p => p.FactionPlanId == planId && p.Email != null)
            .GroupBy(p => p.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        int At(RosterStatus s) => counts.FirstOrDefault(c => c.Status == s)?.Count ?? 0;

        /* Places to claim are a DIFFERENT thing from a roster status: an unclaimed place is on the
         * side already (#1000), it just has nobody behind it yet. The board counts it separately,
         * next to the join numbers, so a leader can see the two kinds of gap. */
        int placesToClaim = await db.EventPlayers.CountAsync(
            p => p.FactionPlanId == planId && p.Email == null && p.ClaimedAt == null
                 && p.ClaimRevokedAt == null, ct);

        return new RecruitingView(
            /* The SHORT name if there is one. The board writes "164 on Raven" and "Raven link",
             * not the full "Task Force Raven": the page is already inside one side, so the long
             * form is noise in a line a leader reads twenty times a day. */
            SideName: plan.ShortName ?? plan.SideName,
            Slug: plan.JoinSlug,
            IsOpen: IsLinkOpen(plan, clock.GetUtcNow()),
            ClosesAt: plan.JoinLinkClosesAt,
            OpenCount: plan.JoinLinkOpenCount,
            OnTheSide: At(RosterStatus.OnTheSide) + At(RosterStatus.Offered),
            WaitingForApproval: At(RosterStatus.WaitingForApproval),
            Waitlisted: At(RosterStatus.Waitlisted),
            PlacesToClaim: placesToClaim,
            Cap: plan.Cap,
            WaitlistWhenFull: plan.WaitlistWhenFull,
            ApproveOffListJoins: plan.ApproveOffListJoins,
            EventName: plan.EventName,
            StartsOn: plan.StartsOn,
            ClosesFollowsEvent: plan.JoinLinkClosesAt is not null && plan.JoinLinkClosesAt == DefaultCloseFor(plan));
    }

    /// <summary>Make the link, or return the one that exists. Idempotent on purpose.</summary>
    public async Task<RecruitingView> OpenLinkAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await PlanAsync(planId, ct);

        if (plan.JoinSlug is null)
        {
            HashSet<string> taken = (await db.FactionPlans
                .Where(p => p.JoinSlug != null)
                .Select(p => p.JoinSlug!)
                .ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);

            plan.JoinSlug = JoinSlug.NextFree(JoinSlug.From(plan.SideName, plan.EventName), taken);
        }

        /* Reopening clears the manual close. The date is left as it is: a leader who reopens a link
         * that closed on its date is telling us the date is wrong, and that is a separate edit they
         * can see, rather than one this call makes silently. */
        plan.JoinLinkClosedAt = null;
        plan.JoinLinkClosesAt ??= DefaultCloseFor(plan);

        await db.SaveChangesAsync(ct);
        return await ViewAsync(planId, ct);
    }

    public async Task<RecruitingView> CloseLinkAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await PlanAsync(planId, ct);
        plan.JoinLinkClosedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return await ViewAsync(planId, ct);
    }

    /// <summary>The cap and the two switches.</summary>
    public async Task<RecruitingView> UpdateSettingsAsync(
        Guid planId, int? cap, bool? waitlist, bool? approve, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await PlanAsync(planId, ct);

        if (cap is { } c)
        {
            if (c < 1) throw new ApiProblemException(400, "capTooSmall", "A cap of less than one place means nobody can join.");
            if (c > 100_000) throw new ApiProblemException(400, "capTooBig", "That cap is not a real side.");
            plan.Cap = c;
        }

        if (waitlist is { } w) plan.WaitlistWhenFull = w;
        if (approve is { } a) plan.ApproveOffListJoins = a;

        await db.SaveChangesAsync(ct);
        return await ViewAsync(planId, ct);
    }

    // ── The joiner's side ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// What the join page shows before anyone signs in. Deliberately thin: the side name, the event
    /// and whether there is room. Nothing about the plan itself, because whoever opened this link
    /// is not on the side yet and may never be.
    /// </summary>
    public async Task<JoinPageView> JoinPageAsync(string slug, CancellationToken ct)
    {
        FactionPlan? plan = await db.FactionPlans
            .FirstOrDefaultAsync(p => p.JoinSlug == slug, ct);

        if (plan is null) throw new ApiProblemException(404, "noSuchLink", "That link does not work.");

        /* Counted here rather than on the join, because this is the page people open. A leader
         * reads it to find out whether the link reached anybody. */
        plan.JoinLinkOpenCount++;
        await db.SaveChangesAsync(ct);

        DateTimeOffset now = clock.GetUtcNow();
        int taken = await PlacesTakenAsync(plan.Id, ct);

        /* P01's hero says who is inviting you: "BARON invites you to join BLUFOR". That is the
         * owner's CALLSIGN, which is what a player in a Facebook group recognises. Their name
         * and address stay out of it. */
        string? invitedBy = await db.FactionStaff.AsNoTracking()
            .Where(f => f.FactionPlanId == plan.Id && f.Role == StaffRole.Owner)
            .Join(db.EventPlayers.AsNoTracking(),
                f => new { f.FactionPlanId, f.AccountId },
                e => new { e.FactionPlanId, AccountId = e.AccountId ?? Guid.Empty },
                (f, e) => e.Callsign)
            .FirstOrDefaultAsync(ct);

        return new JoinPageView(
            SideName: plan.SideName,
            EventName: plan.EventName,
            StartsOn: plan.StartsOn,
            EndsOn: plan.EndsOn,
            IsOpen: IsLinkOpen(plan, now),
            PlacesLeft: plan.Cap is { } cap ? Math.Max(0, cap - taken) : null,
            WaitlistWhenFull: plan.WaitlistWhenFull,
            ShortName: plan.ShortName,
            InvitedBy: invitedBy,
            About: plan.Description,
            FieldName: plan.FieldName,
            TicketUrl: plan.EventSiteUrl,
            Cap: plan.Cap,
            Taken: taken,
            ClosesAt: plan.JoinLinkClosesAt,
            ApproveOffListJoins: plan.ApproveOffListJoins);
    }

    /// <summary>
    /// Where the person asking stands with this side (#1006).
    ///
    /// <para>Signed in, and about themselves only. A person who is not on the side at all gets
    /// the public facts and a status of "none", which is what P03's "full" and "closed" cards
    /// are drawn for.</para>
    /// </summary>
    public async Task<MyJoinState> MyStateAsync(string slug, CancellationToken ct)
    {
        Account account = await gate.RequireAsync(ct);

        FactionPlan? plan = await db.FactionPlans.AsNoTracking()
            .FirstOrDefaultAsync(p => p.JoinSlug == slug, ct);
        if (plan is null) throw new ApiProblemException(404, "noSuchLink", "That link does not work.");

        DateTimeOffset now = clock.GetUtcNow();
        int taken = await PlacesTakenAsync(plan.Id, ct);

        EventPlayer? mine = await db.EventPlayers.AsNoTracking()
            .FirstOrDefaultAsync(p => p.FactionPlanId == plan.Id && p.Email == account.Email, ct);

        int? position = null;
        if (mine is { Status: RosterStatus.Waitlisted })
        {
            /* COUNTED THE SAME WAY THE OFFERS ARE HANDED OUT: longest wait first, then id. A
             * position worked out any other way is a number that does not predict anything, and
             * the one thing a person on a waitlist can be told is that waiting is how you get
             * in. */
            DateTimeOffset theirs = mine.JoinedByLinkAt ?? DateTimeOffset.MaxValue;
            position = 1 + await db.EventPlayers.AsNoTracking()
                .Where(p => p.FactionPlanId == plan.Id
                            && p.Status == RosterStatus.Waitlisted
                            && ((p.JoinedByLinkAt ?? DateTimeOffset.MaxValue) < theirs
                                || ((p.JoinedByLinkAt ?? DateTimeOffset.MaxValue) == theirs && p.Id.CompareTo(mine.Id) < 0)))
                .CountAsync(ct);
        }

        return new MyJoinState(
            PlanId: mine is null ? null : plan.Id,
            SideName: plan.SideName,
            ShortName: plan.ShortName,
            EventName: plan.EventName,
            Status: mine?.Status.ToString() ?? "none",
            LinkIsOpen: IsLinkOpen(plan, now),
            LinkClosedAt: plan.JoinLinkClosedAt ?? plan.JoinLinkClosesAt,
            SideIsFull: plan.Cap is { } cap && taken >= cap,
            WaitlistWhenFull: plan.WaitlistWhenFull,
            WaitlistPosition: position,
            OfferExpiresAt: mine?.OfferExpiresAt,
            Callsign: mine?.Callsign,
            SentToTracking: plan.Status == PlanStatus.InTracking);
    }

    /// <summary>
    /// Join through the link.
    ///
    /// <para>The #990 gate runs first: joining puts a real address on a roster a leader reads and
    /// sends mail to.</para>
    /// </summary>
    public async Task<JoinOutcome> JoinAsync(string slug, string? name, string? callsign, string? team, CancellationToken ct)
    {
        Account account = await gate.RequireAsync(ct);
        /* The same limit as K03's sign-up, checked before anything is written. */
        string? teamClean = Problems.Optional(team, "team", 100);

        FactionPlan? plan = await db.FactionPlans.FirstOrDefaultAsync(p => p.JoinSlug == slug, ct);
        if (plan is null) throw new ApiProblemException(404, "noSuchLink", "That link does not work.");

        DateTimeOffset now = clock.GetUtcNow();
        if (!IsLinkOpen(plan, now))
            throw new ApiProblemException(409, "linkClosed", "This side is not taking joins any more.");

        EventPlayer? existing = await db.EventPlayers
            .FirstOrDefaultAsync(p => p.FactionPlanId == plan.Id && p.Email == account.Email, ct);

        if (existing is not null && existing.Status == RosterStatus.Declined)
        {
            /* A LEADER SAID NO, AND A SECOND TAP DOES NOT UNDO IT (#1224, review B1). Before this,
             * the decline wrote Lapsed and a join moved Lapsed back to OnTheSide, past the cap and
             * past approval. */
            throw new ApiProblemException(409, "declined", "A leader did not accept your join.");
        }

        if (existing is not null && existing.Status != RosterStatus.Lapsed)
        {
            /* ONE LIST. They were imported, or they joined already. Either way this is the same
             * person, so the link binds the row to their account instead of making a second one. */
            existing.AccountId ??= account.Id;
            await db.SaveChangesAsync(ct);
            return new JoinOutcome(plan.Id, existing.Status, AlreadyOnTheList: true);
        }

        /* A LAPSED ROW (offer ran out, or they left the waitlist or gave up a place) JOINS AGAIN
         * THROUGH THE SAME RULES AS A NEW PERSON. Moving it straight to OnTheSide skipped the cap,
         * the waitlist and approval (#1224, review B1). The wait clock restarts: keeping the old
         * JoinedByLinkAt would let somebody whose offer ran out jump the waitlist. */
        bool wasImported = existing is not null && existing.JoinedByLinkAt is null;

        /* NOT on the imported list. The two switches decide what happens now, in this order: a full
         * side waitlists before approval is considered, because a place they cannot have is not
         * something to approve. */
        await SettleOffersAsync(plan.Id, ct);
        int taken = await PlacesTakenAsync(plan.Id, ct);
        bool full = plan.Cap is { } cap && taken >= cap;

        RosterStatus status =
            full && plan.WaitlistWhenFull ? RosterStatus.Waitlisted
            : full ? throw new ApiProblemException(409, "sideFull", "This side is full.")
            : plan.ApproveOffListJoins && !wasImported ? RosterStatus.WaitingForApproval
            : RosterStatus.OnTheSide;

        if (existing is not null)
        {
            existing.AccountId ??= account.Id;
            existing.Status = status;
            existing.OfferExpiresAt = null;
            existing.JoinedByLinkAt = wasImported ? null : now;
            await db.SaveChangesAsync(ct);
            return new JoinOutcome(plan.Id, status, AlreadyOnTheList: true);
        }

        EventPlayer row = new()
        {
            FactionPlanId = plan.Id,
            Email = account.Email,
            Name = Clean(name) ?? account.Email,
            Callsign = Clean(callsign),
            TeamAffiliation = teamClean,
            AccountId = account.Id,
            Status = status,
            JoinedByLinkAt = now,
        };

        db.EventPlayers.Add(row);
        await db.SaveChangesAsync(ct);
        /* BUILT-IN DIAGNOSTICS (#1382). Codes and yes/no flags only, never the name, callsign, team or email.
         * name=False is the signature of a join that lost the form: the row fell back to the email. */
        log.LogInformation("join.rowAdded plan={Plan} status={Status} name={HasName} callsign={HasCallsign} team={HasTeam}",
            plan.Id, status, Clean(name) is not null, row.Callsign is not null, row.TeamAffiliation is not null);
        return new JoinOutcome(plan.Id, status, AlreadyOnTheList: false);
    }

    // ── Approval and the waitlist ─────────────────────────────────────────────────────────────

    /// <summary>Let an off-list joiner onto the side.</summary>
    public async Task ApproveAsync(Guid planId, Guid rowId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await PlanAsync(planId, ct);

        EventPlayer row = await db.EventPlayers
            .FirstOrDefaultAsync(p => p.Id == rowId && p.FactionPlanId == planId, ct)
            ?? throw new ApiProblemException(404, "noSuchPerson", "That person is not on this side.");

        if (row.Status != RosterStatus.WaitingForApproval)
            throw new ApiProblemException(409, "notWaiting", "That person is not waiting for approval.");

        /* THE CAP IS CHECKED HERE, not at join time. Somebody waiting for approval does not hold a
         * place, so the side can fill up while they wait, and approving them is the moment the
         * place is actually taken. */
        int taken = await PlacesTakenAsync(planId, ct);
        if (plan.Cap is { } cap && taken >= cap)
        {
            if (!plan.WaitlistWhenFull)
                throw new ApiProblemException(409, "sideFull", "The side filled up while they were waiting.");
            row.Status = RosterStatus.Waitlisted;
            await db.SaveChangesAsync(ct);
            await TellAsync(plan, row, "waitlisted", ct);
            return;
        }

        row.Status = RosterStatus.OnTheSide;
        row.ApprovedAt = clock.GetUtcNow();
        row.ApprovedByAccountId = me.AccountId;
        await db.SaveChangesAsync(ct);
        await TellAsync(plan, row, "approved", ct);
    }

    /// <summary>Turn an off-list joiner away.</summary>
    public async Task DeclineAsync(Guid planId, Guid rowId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await PlanAsync(planId, ct);

        EventPlayer row = await db.EventPlayers
            .FirstOrDefaultAsync(p => p.Id == rowId && p.FactionPlanId == planId, ct)
            ?? throw new ApiProblemException(404, "noSuchPerson", "That person is not on this side.");

        if (row.Status is not (RosterStatus.WaitingForApproval or RosterStatus.Waitlisted))
            throw new ApiProblemException(409, "notWaiting", "That person is not waiting.");

        row.Status = RosterStatus.Declined;
        await db.SaveChangesAsync(ct);
        await TellAsync(plan, row, "declined", ct);
    }

    /// <summary>
    /// The email that the join screens promise (#1232, M9). Queued after the save, so a failed save
    /// never tells somebody something that did not happen. A row with no address (an unclaimed
    /// place) has nobody to tell, and is skipped.
    /// </summary>
    private async Task TellAsync(FactionPlan plan, EventPlayer row, string kind, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(row.Email)) return;

        string baseUrl = PublicUrls.PlanBase(config);   // one "/plan", whatever shape the setting has (#1381)
        string? url = baseUrl.Length == 0 || plan.JoinSlug is null
            ? null
            : PublicUrls.JoinPage(baseUrl, plan.JoinSlug);

        await notifications.EnqueueAsync(new JoinDecisionJob(
            row.Email, row.Name, plan.ShortName ?? plan.SideName, plan.EventName,
            kind, kind == "offered" ? row.OfferExpiresAt : null, url), ct);
    }

    // ── Offers ────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Expire offers that ran out, then hand every free place to the people who have waited
    /// longest.
    ///
    /// <para>Called at the top of the leader's view and of a join, rather than from a background
    /// job. The two places that read or change how full a side is are the two places where a stale
    /// offer would give a wrong answer, so the state is settled there and nothing can drift while
    /// nobody is looking.</para>
    /// </summary>
    public async Task SettleOffersAsync(Guid planId, CancellationToken ct)
    {
        FactionPlan plan = await PlanAsync(planId, ct);
        DateTimeOffset now = clock.GetUtcNow();

        /* An offer also dies when the link closes or the side goes to Tracking, which is what the
         * board means by "whichever is sooner". Recruiting is over, so a held place is just a
         * place nobody can take. */
        bool recruitingOver = !IsLinkOpen(plan, now);

        List<EventPlayer> offered = await db.EventPlayers
            .Where(p => p.FactionPlanId == planId && p.Status == RosterStatus.Offered)
            .ToListAsync(ct);

        foreach (EventPlayer o in offered)
            if (recruitingOver || o.OfferExpiresAt is null || o.OfferExpiresAt <= now)
            {
                o.Status = RosterStatus.Lapsed;
                o.OfferExpiresAt = null;
            }

        List<EventPlayer> newlyOffered = [];
        if (plan.WaitlistWhenFull && plan.Cap is { } cap && !recruitingOver)
        {
            int held = await db.EventPlayers.CountAsync(
                p => p.FactionPlanId == planId
                     && (p.Status == RosterStatus.OnTheSide || p.Status == RosterStatus.Offered), ct)
                - offered.Count(o => o.Status == RosterStatus.Lapsed);

            int free = cap - held;
            if (free > 0)
            {
                /* LONGEST WAIT FIRST. Any other order makes the waitlist a lottery, and the one
                 * thing a person on it can be told is that waiting is how you get in. */
                List<EventPlayer> next = await db.EventPlayers
                    .Where(p => p.FactionPlanId == planId && p.Status == RosterStatus.Waitlisted)
                    .OrderBy(p => p.JoinedByLinkAt ?? DateTimeOffset.MaxValue)
                    .ThenBy(p => p.Id)
                    .Take(free)
                    .ToListAsync(ct);

                foreach (EventPlayer person in next)
                {
                    person.Status = RosterStatus.Offered;
                    newlyOffered.Add(person);

                    /* The soonest of the three the board names: 48 hours, the link closing, or the
                     * side going to Tracking. The third has no date, so it is handled above by
                     * settling every offer once recruiting is over. */
                    DateTimeOffset until = now + OfferLifetime;
                    if (plan.JoinLinkClosesAt is { } closes && closes < until) until = closes;
                    person.OfferExpiresAt = until;
                }
            }
        }

        await db.SaveChangesAsync(ct);

        /* TELL EACH PERSON ONCE. Settling runs on every read of the leader's page, but a person is
         * only in this list the one time their status flips to Offered. A repeat read finds them
         * already Offered and queues nothing. */
        foreach (EventPlayer person in newlyOffered) await TellAsync(plan, person, "offered", ct);
    }

    /// <summary>Take an offered place.</summary>
    /// <summary>
    /// "No thanks" on P03b, and "Leave the waitlist" above it. Both let somebody out.
    ///
    /// <para>DECLINING AN OFFER FREES THE PLACE AT ONCE. The alternative is letting it sit until
    /// the offer expires, which holds a place nobody wants while the next person on the list
    /// waits for a timer. Saying no is the fastest way to help them.</para>
    ///
    /// <para>Leaving the waitlist is the same action from a different state, so it is one
    /// method: a person is telling the side they are not coming.</para>
    /// </summary>
    public async Task LeaveAsync(Guid planId, CancellationToken ct)
    {
        Account account = await gate.RequireAsync(ct);

        /* The caller's own row first, as AcceptOfferAsync does, so a real plan id and a made-up
         * one answer the same way. */
        EventPlayer? row = await db.EventPlayers
            .FirstOrDefaultAsync(p => p.FactionPlanId == planId && p.Email == account.Email, ct);

        if (row is null)
            throw new ApiProblemException(404, "notOnThisSide", "You are not on this side.");

        if (row.Status is not (RosterStatus.Waitlisted or RosterStatus.Offered))
        {
            /* SOMEBODY ON THE SIDE DOES NOT LEAVE THROUGH THIS DOOR. Taking a confirmed player
             * off their side with one unconfirmed tap is a different action with a different
             * screen, and the boards do not draw it here. */
            throw new ApiProblemException(409, "notWaiting",
                "You are not waiting for a place on this side.");
        }

        bool wasOffered = row.Status == RosterStatus.Offered;
        row.Status = RosterStatus.Lapsed;
        row.OfferExpiresAt = null;
        await db.SaveChangesAsync(ct);

        /* A DECLINED OFFER IS A FREE PLACE NOW. Settling hands it to the next person on the
         * waitlist in the same request, rather than leaving it until a timer notices. */
        if (wasOffered) await SettleOffersAsync(planId, ct);
    }

    public async Task<JoinOutcome> AcceptOfferAsync(Guid planId, CancellationToken ct)
    {
        Account account = await gate.RequireAsync(ct);

        /* THE CALLER'S OWN ROW FIRST, before the plan is touched at all.
         *
         * Settling offers reads the plan, which answers 404 when it does not exist. Doing that
         * first let anybody with an account tell a real plan id from a made-up one, because a real
         * one came back 409 and a made-up one 404. Ids are random, so this was not a way in, but
         * it is the kind of difference the route matrix exists to catch, and it found this. */
        bool onThisPlan = await db.EventPlayers
            .AnyAsync(p => p.FactionPlanId == planId && p.Email == account.Email, ct);

        if (!onThisPlan)
            throw new ApiProblemException(404, "noOffer", "There is no place being held for you.");

        await SettleOffersAsync(planId, ct);

        EventPlayer? row = await db.EventPlayers
            .FirstOrDefaultAsync(p => p.FactionPlanId == planId && p.Email == account.Email, ct);

        if (row is null || row.Status != RosterStatus.Offered)
            throw new ApiProblemException(409, "noOffer", "There is no place being held for you.");

        row.Status = RosterStatus.OnTheSide;
        row.OfferExpiresAt = null;
        await db.SaveChangesAsync(ct);
        return new JoinOutcome(planId, RosterStatus.OnTheSide, AlreadyOnTheList: true);
    }

    // ── Places to claim, C03b (#1002) ─────────────────────────────────────────────────────────

    /// <summary>
    /// Every place to claim on a side, for the leader's C03b list.
    ///
    /// <para>Staff only, and it carries the addresses, because the point of the screen is deciding
    /// whether the person who picked "Sam Patel" really is Sam Patel.</para>
    /// </summary>
    public async Task<PlacesView> PlacesAsync(Guid planId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);
        FactionPlan plan = await PlanAsync(planId, ct);
        DateTimeOffset now = clock.GetUtcNow();

        var rows = await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == planId && p.ClaimTokenHash != null)
            .OrderBy(p => p.Name)
            .Select(p => new PlaceRow(
                p.Id,
                p.Name,
                p.ImportSource,
                p.ClaimedAt == null
                    ? (p.ClaimRevokedAt != null || p.ClaimTokenExpiresAt <= now ? "closed" : "open")
                    : p.ClaimedByName ? "needsApproval" : "claimedByOwnLink",
                p.Email,
                p.Callsign,
                p.AccountId != null))
            .ToListAsync(ct);

        return new PlacesView(
            plan.ShortName ?? plan.SideName,
            plan.JoinSlug,
            rows,
            rows.Count(r => r.Status == "open"),
            rows.Count(r => r.Status is "needsApproval" or "claimedByOwnLink"),
            rows.Count(r => r.Status == "needsApproval"));
    }

    /// <summary>
    /// "Not him": the leader says the claimer is not the person on their list.
    ///
    /// <para>The place goes back to OPEN rather than being deleted, with its name intact. The
    /// person on the leader's list has not stopped existing because a stranger guessed their
    /// name.</para>
    /// </summary>
    public async Task ReopenPlaceAsync(Guid planId, Guid placeId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);

        EventPlayer place = await db.EventPlayers
            .FirstOrDefaultAsync(p => p.Id == placeId && p.FactionPlanId == planId, ct)
            ?? throw new ApiProblemException(404, "noSuchPlace", "That place is not on this side.");

        /* A CLOSED PLACE comes back too (#1226, M2). A place closed by hand or by the old bug is
         * revoked and was never claimed. Nothing else undoes that, and its person has not stopped
         * existing. */
        if (place.ClaimedAt is null && place.ClaimRevokedAt is not null && place.Email is null)
        {
            place.ClaimRevokedAt = null;
            activity.Record(planId, "roster.placeReopened", place.Name);
            await db.SaveChangesAsync(ct);
            return;
        }

        if (!place.ClaimedByName || place.Status != RosterStatus.WaitingForApproval)
            throw new ApiProblemException(409, "notWaiting", "That place is not waiting for you.");

        place.Email = null;
        place.AccountId = null;
        place.ClaimedAt = null;
        place.ClaimedByName = false;
        place.Status = RosterStatus.OnTheSide;
        activity.Record(planId, "roster.placeReopened", place.Name);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// A new claim link for one place that nobody has taken (#1228, review M3).
    ///
    /// <para>The old token is stored as a hash only, so it can never be shown again. A leader who
    /// lost the import page, or whose link expired, needs a fresh one. This replaces the hash, so the
    /// old link stops working at once: two live links for one place would be two ways in.</para>
    ///
    /// <para>Refused for a place that is already taken or waiting for approval. A new link there
    /// would let a second person claim a place that has an owner.</para>
    /// </summary>
    public async Task<ClaimLink> NewPlaceLinkAsync(Guid planId, Guid placeId, CancellationToken ct)
    {
        await access.RequireAsync(planId, PlanRole.CoLeader, ct);

        EventPlayer place = await db.EventPlayers
            .FirstOrDefaultAsync(p => p.Id == placeId && p.FactionPlanId == planId && p.ClaimTokenHash != null, ct)
            ?? throw new ApiProblemException(404, "noSuchPlace", "That place is not on this side.");

        if (place.ClaimedAt is not null || place.Email is not null)
            throw new ApiProblemException(409, "placeTaken", "Somebody has taken that place already.");

        string token = EventPlayerClaim.NewToken();
        place.ClaimTokenHash = EventPlayerClaim.Hash(token);
        place.ClaimTokenExpiresAt = clock.GetUtcNow() + EventPlayerClaim.Lifetime;
        place.ClaimRevokedAt = null;
        activity.Record(planId, "roster.placeLinkRenewed", place.Name);
        await db.SaveChangesAsync(ct);

        return new ClaimLink(place.Name, token);
    }

    // ── Shared rules ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Places held right now. The one definition, used by the join, the approval and the view, so
    /// the number a leader reads is the number the rule uses.
    /// </summary>
    public Task<int> PlacesTakenAsync(Guid planId, CancellationToken ct) =>
        db.EventPlayers.CountAsync(
            p => p.FactionPlanId == planId
                 && (p.Status == RosterStatus.OnTheSide || p.Status == RosterStatus.Offered), ct);

    /// <summary>
    /// Is the link taking joins? Closed by hand, past its date, or the side is in Tracking: the
    /// board treats all three the same way, because each means recruiting is over.
    /// </summary>
    public static bool IsLinkOpen(FactionPlan plan, DateTimeOffset now) =>
        plan.JoinSlug is not null
        && plan.JoinLinkClosedAt is null
        && (plan.JoinLinkClosesAt is null || plan.JoinLinkClosesAt > now)
        && plan.Status != PlanStatus.InTracking
        && plan.Status != PlanStatus.Ended;

    /// <summary>
    /// The link closes at 23:59 two days before the event starts, in the plan's own zone. The board
    /// shows "link closes Thu Dec 10, 23:59" for an event on Dec 12. FactionPlanService moves the
    /// close time with the event when the leader has not set it by hand (#1232).
    /// </summary>
    public static DateTimeOffset? DefaultCloseFor(FactionPlan plan)
    {
        if (plan.StartsOn is not { } start) return null;

        TimeZoneInfo zone = TimeZoneInfo.Utc;
        if (plan.TimeZone is { } id)
        {
            try { zone = TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { /* an unknown zone is not a reason to refuse a link */ }
            catch (InvalidTimeZoneException) { }
        }

        DateTime localClose = start.AddDays(-2).ToDateTime(new TimeOnly(23, 59));

        /* RETURNED IN UTC. The zone is used to work out WHICH instant 23:59 local is, and then the
         * offset is dropped: Npgsql refuses a DateTimeOffset whose offset is not zero for a
         * `timestamp with time zone` column, so a plan in America/Chicago threw on save.
         *
         * Every test plan had no start date, so this method returned null and the whole line was
         * never reached. It failed the first time a real plan with dates opened a link. */
        return new DateTimeOffset(localClose, zone.GetUtcOffset(localClose)).ToUniversalTime();
    }

    private async Task<FactionPlan> PlanAsync(Guid planId, CancellationToken ct) =>
        await db.FactionPlans.FirstOrDefaultAsync(p => p.Id == planId, ct)
        ?? throw new ApiProblemException(404, "noSuchPlan", "That plan does not exist.");

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

public sealed record RecruitingView(
    string SideName, string? Slug, bool IsOpen, DateTimeOffset? ClosesAt, int OpenCount,
    int OnTheSide, int WaitingForApproval, int Waitlisted, int PlacesToClaim,
    int? Cap, bool WaitlistWhenFull, bool ApproveOffListJoins,
    /* C04's ready-to-paste post names the event and the date, because a Facebook group sees a
     * dozen posts a day and "we are recruiting" tells nobody which game. */
    string? EventName = null, DateOnly? StartsOn = null,
    bool ClosesFollowsEvent = false);

/// <summary>
/// The public join page, P01 (#1005).
///
/// <para>EVERY FIELD HERE IS PUBLIC. The page sits behind a link in a Facebook group, so anybody
/// who has the link sees all of it, signed in or not. The roster, the addresses on it and the
/// opposing side's details are not here and must never be added.</para>
///
/// <para>The counts ARE here, unlike the shared link's preview card. This page is fetched live
/// every time, so a count on it is right; a count baked into a cached preview is not.</para>
/// </summary>
public sealed record JoinPageView(
    string SideName, string EventName, DateOnly? StartsOn, DateOnly? EndsOn,
    bool IsOpen, int? PlacesLeft, bool WaitlistWhenFull,
    /* P01's own blocks, in the order the board draws them. */
    /* The SHORT name, where the board uses one. P01's hero says "Task Force Raven", and then
     * every line under it says "Raven places", "36 places left on Raven", "Join Raven". A player
     * reads the long form once and the short one six times. */
    string? ShortName = null,
    string? InvitedBy = null, string? About = null, string? FieldName = null,
    string? TicketUrl = null, int? Cap = null, int Taken = 0,
    DateTimeOffset? ClosesAt = null, bool ApproveOffListJoins = true);

public sealed record JoinOutcome(Guid PlanId, RosterStatus Status, bool AlreadyOnTheList);

/// <summary>
/// Where one person stands with one side (#1006, boards P03, P03b and P04).
///
/// <para>THIS IS ABOUT THE PERSON ASKING, and nobody else. A waitlist position is their own place
/// in the queue, not a list of who is ahead of them. Somebody waiting may not see the roster.</para>
/// </summary>
public sealed record MyJoinState(
    Guid? PlanId,
    string SideName,
    string? ShortName,
    string EventName,
    string Status,
    bool LinkIsOpen,
    DateTimeOffset? LinkClosedAt,
    bool SideIsFull,
    bool WaitlistWhenFull,
    /* P03b: "You are 3rd on the waitlist." Their own number, counted the same way the offers
     * are handed out, so the number means what it says. */
    int? WaitlistPosition,
    DateTimeOffset? OfferExpiresAt,
    string? Callsign,
    /* P04's third line: "When BARON sends Raven, Raven opens in BLUFOR Tracking; we email you." */
    bool SentToTracking);

/// <summary>One row of C03b (#1002).</summary>
public sealed record PlaceRow(
    Guid Id, string Name, string? From, string Status, string? Email, string? Callsign, bool HasAccount);

public sealed record PlacesView(
    string SideName, string? Slug, IReadOnlyList<PlaceRow> Places,
    int Open, int Claimed, int NeedApproval);
