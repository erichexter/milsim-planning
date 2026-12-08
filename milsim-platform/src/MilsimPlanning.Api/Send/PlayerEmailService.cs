using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Email;

namespace MilsimPlanning.Api.Send;

public sealed record PlayerEmailView(Guid PlayerId, string State, DateTimeOffset? SentAt, string? Error);

/// <summary>
/// Planning's own "your side is in BLUFOR Tracking" email (#1055, review 2 M7, README step 7).
///
/// <para><b>WHY PLANNING SENDS IT.</b> Tracking's own invite cannot be sent to one person, has no store
/// links, links to a tailnet address by default and sends nothing without its own key. A player who lost
/// the mail or clicked a dead link had no way back. Planning keeps one row for each player
/// (<see cref="SendEmail"/>), so a resend is one row and "did this person get it" is a lookup.</para>
///
/// <para><b>WHO.</b> The people who were sent to Tracking: on the side, with a CONFIRMED email (README step 7,
/// G02, M1c review M7). Not the sender (the owner of the game), not a place nobody claimed (no address), not a
/// waitlisted person. Not a person whose address came only from a ticket export or a pasted list: they never
/// asked for a BLUFOR mail, and they are in Tracking with no role until they confirm. Confirming later does not
/// mail them by itself: a leader can use "Resend our email to one player".</para>
///
/// <para><b>WHAT IT SAYS.</b> The side, the game, the start, the two store links and one instruction:
/// sign in with THIS address. Tracking matches the roster row by email, so another address finds nothing.
/// The mail holds no code and no link that logs anybody in, so a forwarded mail gives away nothing.</para>
/// </summary>
public sealed class PlayerEmailService(
    AppDbContext db, IEmailService email, IConfiguration config, TimeProvider clock)
{
    /// <summary>One resend for each player a minute. Without it the button is a way to mail somebody forty times.</summary>
    public static readonly TimeSpan ResendGap = TimeSpan.FromSeconds(60);

    public sealed record Links(string AppStore, string PlayStore);

    /// <summary>The two store links from configuration. Null when either is missing or is not an https address.</summary>
    public Links? StoreLinks()
    {
        string? apple = config["Send:AppStoreUrl"], google = config["Send:PlayStoreUrl"];
        static bool Ok(string? u) => Uri.TryCreate(u, UriKind.Absolute, out Uri? x) && x.Scheme == Uri.UriSchemeHttps;
        return Ok(apple) && Ok(google) ? new Links(apple!, google!) : null;
    }

    /// <summary>
    /// Keeps the players whose account has confirmed its email. Worked out in code, like the send check does,
    /// because "confirmed" compares two columns of the account.
    /// </summary>
    private async Task<List<EventPlayer>> ConfirmedOnlyAsync(List<EventPlayer> players, CancellationToken ct)
    {
        List<Guid> ids = [.. players.Where(p => p.AccountId is not null).Select(p => p.AccountId!.Value).Distinct()];
        HashSet<Guid> confirmed = (await db.Accounts.AsNoTracking().Where(a => ids.Contains(a.Id)).ToListAsync(ct))
            .Where(a => a.IsEmailConfirmed).Select(a => a.Id).ToHashSet();
        return [.. players.Where(p => p.AccountId is { } id && confirmed.Contains(id))];
    }

    // ── The step: everybody not yet emailed ─────────────────────────────────────────────────────

    /// <summary>
    /// Emails each player who has not been emailed yet, and records each outcome. A player emailed on an
    /// earlier try is skipped, so a retry of a part that half worked does not mail anybody twice.
    /// </summary>
    public async Task<(int Sent, int Failed, int Already)> SendPendingAsync(SendJob job, FactionPlan plan, string senderEmail, CancellationToken ct)
    {
        Links links = StoreLinks() ?? throw new StepFailure("The App Store and Google Play links are not set on the server. Tell support, then retry.");
        string side = plan.ShortName ?? plan.SideName;
        string sender = senderEmail.ToLowerInvariant();

        List<EventPlayer> players = await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == plan.Id && p.Status == RosterStatus.OnTheSide && p.Email != null)
            .OrderBy(p => p.Email).ToListAsync(ct);
        players = players.Where(p => p.Email!.ToLowerInvariant() != sender).ToList();
        players = await ConfirmedOnlyAsync(players, ct);
        Dictionary<Guid, SendEmail> rows = await db.SendEmails.Where(x => x.FactionPlanId == plan.Id).ToDictionaryAsync(x => x.EventPlayerId, ct);

        var todo = new List<(EventPlayer Player, SendEmail Row)>();
        int already = 0;
        foreach (EventPlayer p in players)
        {
            if (!rows.TryGetValue(p.Id, out SendEmail? row))
            {
                row = new SendEmail { FactionPlanId = plan.Id, SendJobId = job.Id, EventPlayerId = p.Id, UpdatedAt = clock.GetUtcNow() };
                db.SendEmails.Add(row);
            }
            if (row.SentAt is not null) already++;
            else todo.Add((p, row));
        }

        EmailBatchResult result = await email.SendBatchAsync([.. todo.Select(t => Build(plan, side, t.Player, links, TrackingRunnersPolicy.Runs(plan.TrackingRunners, t.Player.UnitRole, t.Player.IsTracker)))], ct);
        Dictionary<string, EmailOutcome> byAddress = result.Outcomes.GroupBy(o => o.To).ToDictionary(g => g.Key, g => g.Last());
        int sent = 0, failed = 0;
        foreach ((EventPlayer p, SendEmail row) in todo)
        {
            row.Attempts++;
            row.UpdatedAt = clock.GetUtcNow();
            if (byAddress.TryGetValue(p.Email!, out EmailOutcome? o) && o.Ok) { row.SentAt = clock.GetUtcNow(); row.LastError = null; sent++; }
            else { row.LastError = Clip(o?.Error ?? "The mail service gave no answer for this address."); failed++; }
        }
        await db.SaveChangesAsync(ct);
        return (sent, failed, already);
    }

    // ── Resend to one player ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Sends the mail again to one player. The CALLER checks who may (<see cref="SendJobService.ResendEmailAsync"/>):
    /// this class also runs in the background, where nobody is signed in. Only a player the send reached: a
    /// person added to the roster later is not in Tracking, so telling them to sign in would send them nowhere.
    /// </summary>
    public async Task<PlayerEmailView> ResendAsync(Guid planId, Guid playerId, CancellationToken ct)
    {

        SendJob? job = await db.SendJobs.AsNoTracking().Where(j => j.FactionPlanId == planId).OrderByDescending(j => j.CreatedAt).FirstOrDefaultAsync(ct);
        if (job is null || job.State != SendJobState.Done)
            throw new ApiProblemException(409, "notInTracking", "The side is not in BLUFOR Tracking yet. Send it first.");

        EventPlayer player = await db.EventPlayers.AsNoTracking().FirstOrDefaultAsync(p => p.Id == playerId && p.FactionPlanId == planId, ct)
            ?? throw new ApiProblemException(404, "noSuchPlayer", "That player is not on this side.");
        SendEmail row = await db.SendEmails.FirstOrDefaultAsync(x => x.FactionPlanId == planId && x.EventPlayerId == playerId, ct)
            ?? throw new ApiProblemException(409, "notSent", "That player was not part of the send, so Tracking does not know them yet.");
        if (player.Email is null || player.Status != RosterStatus.OnTheSide)
            throw new ApiProblemException(409, "notSent", "That player has no email or is not on the side.");
        if ((await ConfirmedOnlyAsync([player], ct)).Count == 0)
            throw new ApiProblemException(409, "notConfirmed", "That player has not confirmed their email, so we send them no mail.");

        DateTimeOffset now = clock.GetUtcNow();
        if (row.UpdatedAt + ResendGap > now)
            throw new ApiProblemException(429, "resendTooSoon", "That player was emailed a moment ago. Wait a minute, then try again.", row.UpdatedAt + ResendGap - now);

        Links links = StoreLinks() ?? throw new ApiProblemException(503, "storeLinksMissing", "The app links are not set on the server. Tell support.");
        FactionPlan plan = await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId, ct);
        row.Attempts++;
        row.UpdatedAt = now;
        try
        {
            await email.SendAsync(Build(plan, plan.ShortName ?? plan.SideName, player, links, TrackingRunnersPolicy.Runs(plan.TrackingRunners, player.UnitRole, player.IsTracker)), ct);
            row.SentAt = now;
            row.LastError = null;
        }
        catch (EmailSendException)
        {
            row.LastError = "The mail service refused it.";
        }
        await db.SaveChangesAsync(ct);
        if (row.LastError is not null)
            throw new ApiProblemException(502, "emailNotSent", "The mail service did not take the email. Try again in a minute.");
        return new PlayerEmailView(playerId, "sent", row.SentAt, null);
    }

    // ── The words ───────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The mail. A person who is expected to run Tracking (<paramref name="runsTracking"/>) gets the app mail:
    /// store links and "sign in with this address". Everybody else gets the event mail with no app push and one
    /// line that the app is optional for them (#1207). The mail never names an internal setting.
    /// </summary>
    public static OutgoingEmail Build(FactionPlan plan, string side, EventPlayer player, Links links, bool runsTracking = true)
    {
        string first = (player.Name ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "there";
        string when = plan.StartsOn is { } d && plan.StartsAtTime is { } t ? d.ToDateTime(t).ToString("dddd MMMM d, HH:mm", CultureInfo.InvariantCulture) : null!;
        string address = player.Email!;
        string intro = $"{plan.EventName} · {side}" + (when is null ? "" : $" · {when}");

        if (!runsTracking)
        {
            string subject2 = $"{plan.EventName}: you are on {side}";
            string note = $"The BLUFOR Tracking app is optional for you. Your squad has its own tracker. You can install it if you want to.";
            string text2 = $"Hi {first},\n\n{intro}\n\nYou are on {side} for {plan.EventName}. Your leaders have your place.\n\n{note}\n";
            string html2 = EmailHtml.Paragraphs($"You are on {side}", $"Hi {first},", intro, $"You are on {side} for {plan.EventName}. Your leaders have your place.", note);
            return new OutgoingEmail(address, subject2, html2, text2);
        }

        string subject = $"{side} is in BLUFOR Tracking: {plan.EventName}";
        string how = $"Open the app and sign in, or create an account, with this email address: {address}. Use this address and no other. Your place on {side} is kept under it.";

        string text = $"Hi {first},\n\n{intro}\n\n{side} is now in BLUFOR Tracking.\n\nGet the app:\nApp Store: {links.AppStore}\nGoogle Play: {links.PlayStore}\n\n{how}\n";
        string html = EmailHtml.Paragraphs($"{side} is in BLUFOR Tracking", $"Hi {first},", intro, "Get the app, then sign in with this email address.", how)
            .Replace("</div>", $"<p><a href=\"{EmailHtml.Encode(links.AppStore)}\">Get it on the App Store</a><br><a href=\"{EmailHtml.Encode(links.PlayStore)}\">Get it on Google Play</a></p></div>");
        return new OutgoingEmail(address, subject, html, text);
    }

    private static string Clip(string s) => s.Length <= 300 ? s : s[..299] + "…";
}
