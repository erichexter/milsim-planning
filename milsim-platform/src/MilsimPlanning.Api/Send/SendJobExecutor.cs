using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Files;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Infrastructure;
using MilsimPlanning.Api.Maps;

namespace MilsimPlanning.Api.Send;

/// <summary>A part that cannot go on, with the sentence to show the sender. It stops the job; it is not a crash.</summary>
public sealed class StepFailure(string message) : Exception(message);

/// <summary>
/// Does a send job's parts in order, as the sender (#1051, README steps 1 to 6, board G04's rows).
///
/// <para><b>EVERY PART READS TRACKING BEFORE IT WRITES.</b> Tracking's units, points and zones have no
/// idempotency key, so a second write makes a second one. A part that stopped halfway, or whose answer
/// was lost, is run again from the top, and each write is guarded by what Tracking already holds:
/// units by (kind, parent, name), points by what they are and who sees them, zones by their shape, the
/// game by name, start and "not one the sender had before this send". The roster and the map are
/// upserts. The first order carries a client id, which Tracking uses as its idempotency key. So running
/// the same job twice over the same game adds nothing.</para>
///
/// <para><b>EVERY PART IS CHECKED BY A READ AFTER IT WRITES</b> ("every G09 row lands in Tracking,
/// checked by GET"): a part is done when Tracking shows it, not when Tracking answered.</para>
///
/// <para><b>WHAT IS NEVER SENT.</b> A point or zone marked "Leaders" is filtered out here and nowhere
/// else needs to remember; so is every unclaimed place (no email). A zone for one platoon or squad is
/// held back too: Tracking's zones have no audience, so it would show to everybody.</para>
///
/// <para>Each part is saved before and after it runs. A part that was Running when the server stopped
/// has an unknown result and simply runs again. It never touches the sender's own roster row, so the
/// owner is never re-imported with a lower role.</para>
/// </summary>
public sealed class SendJobExecutor(AppDbContext db, ITrackingApi tracking, TrackingMeta meta, SenderTokenService tokens, SenderTokenProtector protector, PlayerEmailService playerEmails, LocalFileService files, TimeProvider clock, ILogger<SendJobExecutor> log, IConfiguration config)
{
    public static readonly (string Key, string Title)[] Parts =
    [
        ("game", "Game and co-leaders"),
        ("units", "Units and roster"),
        ("map", "AO boundary, grid, base layer"),
        ("points", "Points and zones"),
        ("briefing", "Event briefing"),
        ("firstOrder", "First order"),
        ("emails", "Emails and walk-up code"),
    ];

    /// <summary>The one part of an update (#1065): the roster changes a leader ticked. The map, briefing and start are #1066.</summary>
    public static readonly (string Key, string Title)[] UpdateParts = [("roster", "Roster changes"), ("rename", "Unit names"), ("start", "Start time")];

    private sealed record Result(string Detail, bool Skipped = false);

    private sealed class Run(SendJob job, FactionPlan plan, TrackingToken token, Account sender, CancellationToken ct)
    {
        public SendJob Job { get; } = job;
        public FactionPlan Plan { get; } = plan;
        public TrackingToken Token { get; } = token;
        public Account Sender { get; } = sender;
        public CancellationToken Ct { get; } = ct;
        public Guid EventId => Job.TrackingEventId ?? throw new StepFailure("The game is not in Tracking yet.");
        public uint SenderWire => (uint)(Job.SenderWireId ?? throw new StepFailure("The sender's place in the game is not known yet."));
        public string Side => Plan.ShortName ?? Plan.SideName;
    }

    public async Task RunAsync(Guid jobId, CancellationToken ct)
    {
        SendJob job = await db.SendJobs.Include(j => j.Steps).FirstAsync(j => j.Id == jobId, ct);
        /* ONLY A JOB THE QUEUE OWNS RUNS (#1282). The queue holds job ids, and an id can be in it twice: the start-up
         * scan reads the table while a request enqueues the same new job, and a scheduler tick can race a "send now".
         * The second run then meets a job in another state. A DONE job has nothing left. A STOPPED job waits for its
         * sender to press Retry, which sets it Queued first. Running it here would be a retry nobody asked for, and
         * it would repeat every call of the part that stopped. Scheduled and on-hold jobs are not due yet. */
        if (job.State is not (SendJobState.Queued or SendJobState.Running)) return;
        FactionPlan plan = await db.FactionPlans.FirstAsync(p => p.Id == job.FactionPlanId, ct);

        job.State = SendJobState.Running;
        job.Error = null;
        await db.SaveChangesAsync(ct);

        TrackingToken? token = await tokens.OpenAsync(job.FactionPlanId, job.SenderAccountId, ct);
        Account? sender = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == job.SenderAccountId, ct);
        if (token is null || sender is null)
        {
            await StopAsync(job, job.Steps.OrderBy(s => s.Order).First(s => s.State is not (SendStepState.Done or SendStepState.Skipped)), plan,
                "The sender's Tracking access is missing. Open Send to Tracking and send again.", ct);
            return;
        }

        var run = new Run(job, plan, token.Value, sender, ct);
        foreach (SendStep step in job.Steps.OrderBy(s => s.Order).Where(s => s.State is not (SendStepState.Done or SendStepState.Skipped)).ToList())
        {
            step.State = SendStepState.Running;
            step.Attempts++;
            step.Error = null;
            await db.SaveChangesAsync(ct);
            try
            {
                /* WHAT THE FIRST SEND SAVED IS WHAT EACH PART SAW (#1295). The plan is not locked during a send, and a
                 * stopped send can wait hours for its retry. Reading the whole plan once at the end would save an edit made
                 * after a part ran as "sent", and G06 would never list it. So the state is read before the part runs and
                 * only that part's fields are kept. A later edit then differs from the baseline and shows as a change. */
                SentState? beforePart = job.Kind == SendJobKinds.Update ? null : await SentState.BuildAsync(db, plan, sender.Email, ct);
                Result result = await RunStepAsync(step.Key, run);
                if (beforePart is not null)
                    job.SentSnapshotJson = SendChangesService.Settle(SentState.FromJson(job.SentSnapshotJson), beforePart, step.Key).ToJson();
                step.State = result.Skipped ? SendStepState.Skipped : SendStepState.Done;
                step.Detail = Clip(result.Detail, 500);
                step.FinishedAt = clock.GetUtcNow();
                Log(job, $"{Title(step.Key)}: {result.Detail}");
                await db.SaveChangesAsync(ct);
                // Built-in diagnostics: each part's state change, with ids and codes only (no name, email or token).
                log.LogInformation("Send job {JobId} part {Part}: Running -> {State} (attempt {Attempt})", job.Id, step.Key, step.State, step.Attempts);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;   // the server is stopping: the part stays Running and runs again at start-up
            }
            catch (Exception ex)
            {
                /* Tracking refused the sender's token: it was revoked, or the account is gone. It is no use again, so it is
                 * marked for replacement, and the retry (made in the sender's session) makes a new one instead of reusing it. */
                // ONLY A 401. A 403 means Tracking knows the token and the person may not do this (they are not in the game, or
                // their rank is too low). That token is good, and marking it lost sent them round the sign-in loop (#1292, M7).
                if (ex is TrackingApiException { Status: 401 })
                    await SenderTokenService.QueueRevokeAsync(db, plan.Id, job.SenderAccountId, SenderTokenService.ReasonLost, clock.GetUtcNow(), ct);
                await StopAsync(job, step, plan, Explain(ex), ct);
                log.LogWarning("Send job {JobId} part {Part}: Running -> Failed (attempt {Attempt}, code {Code})", job.Id, step.Key, step.Attempts, FailureCode(ex));
                return;
            }
        }

        // What was sent, kept for G06's "changes since the last send" (#1064). It is written in the same save as Done,
        // so a job is never Done without it.
        if (job.Kind == SendJobKinds.Update)
        {
            // An update moves the baseline only for what it settled. Capturing the whole plan would hide every
            // change that was not sent (a map edit, an unticked move) from the next list.
            job.SentSnapshotJson = await SettledAsync(job, plan, ct);
            job.State = SendJobState.Done;
            job.FinishedAt = clock.GetUtcNow();
            Log(job, "update sent");
            await db.SaveChangesAsync(ct);
            return;
        }
        // The baseline was kept part by part above. A job with no part to run (all were Done before this code) has none.
        job.SentSnapshotJson ??= (await SentState.BuildAsync(db, plan, sender.Email, ct)).ToJson();
        job.State = SendJobState.Done;
        job.FinishedAt = clock.GetUtcNow();
        plan.Status = PlanStatus.InTracking;
        plan.UpdatedAt = clock.GetUtcNow();
        Log(job, $"{run.Side} is in BLUFOR Tracking");
        await db.SaveChangesAsync(ct);
    }

    private async Task StopAsync(SendJob job, SendStep step, FactionPlan plan, string message, CancellationToken ct)
    {
        step.State = SendStepState.Failed;
        step.Error = Clip(message, 500);
        job.State = SendJobState.Stopped;
        job.Error = Clip(message, 500);
        Log(job, $"{Title(step.Key)} failed: {message}");
        SendStep? next = job.Steps.OrderBy(s => s.Order).FirstOrDefault(s => s.Order > step.Order);
        Log(job, next is null ? "stopped" : $"stopped before {Title(next.Key).ToLowerInvariant()}");
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The sentence for a failed part. Tracking's own words when it gave a reason; never a token or a stack.</summary>
    private string Explain(Exception ex)
    {
        switch (ex)
        {
            case StepFailure f: return f.Message;
            case TrackingCapException c: return c.Message;
            case TrackingUnavailableException: return "BLUFOR Tracking did not answer. Nothing was lost. Retry the failed part.";
            case TrackingFeatureMissingException f: return $"BLUFOR Tracking does not have '{f.Feature}' yet.";
            case TrackingApiException { Status: 401 }:
                return "BLUFOR Tracking no longer accepts the sender's access. Open Send to Tracking and send again.";
            case TrackingApiException { Status: 403 }:
                return "BLUFOR Tracking does not let the sender change this game. They may not be in it, or their role is too low. Ask the leader who sent it to send the \"co-leader added\" change first.";
            case TrackingApiException a: return $"BLUFOR Tracking refused it: {a.Message}";
            default:
                log.LogError(ex, "A send job part failed with an unexpected error");
                return "Something went wrong on our side. Retry the failed part. If it fails again, tell support.";
        }
    }

    private Task<Result> RunStepAsync(string key, Run r) => key switch
    {
        "game" => GameAsync(r),
        "units" => UnitsAsync(r),
        "map" => AreaAsync(r, SendUpdatePlan.AreaMap, MapAsync),
        "points" => PointsStepAsync(r),
        "roster" => RosterUpdateAsync(r),
        "briefing" => BriefingAsync(r),
        "rename" => RenameUnitsAsync(r),
        "start" => StartUpdateAsync(r),
        "firstOrder" => FirstOrderAsync(r),
        "emails" => EmailsAsync(r),
        _ => throw new StepFailure($"Unknown part '{key}'."),
    };

    // ── Update: the roster changes after the send (#1065) ───────────────────────────────────────

    /// <summary>The last finished job that kept a baseline, other than this one.</summary>
    private async Task<SentState> BaselineAsync(SendJob job, CancellationToken ct)
    {
        SendJob last = await db.SendJobs.AsNoTracking()
            .Where(j => j.FactionPlanId == job.FactionPlanId && j.Id != job.Id && j.State == SendJobState.Done && j.SentSnapshotJson != null)
            .OrderByDescending(j => j.FinishedAt).FirstOrDefaultAsync(ct)
            ?? throw new StepFailure("There is no earlier send to update from. Send the side first.");
        return SentState.FromJson(last.SentSnapshotJson) ?? throw new StepFailure("The last send has no saved record. Send the side again.");
    }

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private async Task<string> SettledAsync(SendJob job, FactionPlan plan, CancellationToken ct)
    {
        SentState then = await BaselineAsync(job, ct);
        UpdateRequest req = JsonSerializer.Deserialize<UpdateRequest>(job.UpdateJson ?? "{}", Web) ?? new([], []);
        SentState now = await SentState.BuildAsync(db, plan, then.SenderEmail, ct);
        return SendUpdatePlan.Settle(then, now, req.DoneKeys ?? []).ToJson();
    }

    /// <summary>Records what a part settled. The saved baseline moves only for these, so a part that did not run leaves its changes on the list.</summary>
    private static void AddDone(Run r, IEnumerable<string> keys)
    {
        UpdateRequest req = JsonSerializer.Deserialize<UpdateRequest>(r.Job.UpdateJson ?? "{}", Web) ?? new([], []);
        r.Job.UpdateJson = JsonSerializer.Serialize(req with { DoneKeys = [.. (req.DoneKeys ?? []).Union(keys)] }, Web);
    }

    /// <summary>Runs a part of the first send as a part of an update too. In an update it settles the whole area the part writes.</summary>
    private async Task<Result> AreaAsync(Run r, string area, Func<Run, Task<Result>> part)
    {
        Result result = await part(r);
        if (r.Job.Kind == SendJobKinds.Update) AddDone(r, [area]);
        return result;
    }

    // ── Update: the start time (#1066) ──────────────────────────────────────────────────────────

    private async Task<Result> StartUpdateAsync(Run r)
    {
        DateTimeOffset start = TrackingSendPlan.StartUtc(r.Plan.StartsOn, r.Plan.StartsAtTime, r.Plan.TimeZone)
            ?? throw new StepFailure("The start date, time or time zone is missing, so the new start cannot be sent.");
        // One PUT moves the game, and Tracking moves the live walk-up codes with it (EventLifecycleEndpoints.cs:61-72).
        TrackingEventDetail now = await tracking.GetEventAsync(r.Token, r.EventId, r.Ct);
        if (now.StartsAt.UtcDateTime != start.UtcDateTime)
        {
            (DateTimeOffset? end, string? zone) = await EndAndZoneAsync(r, start);
            await tracking.EditEventAsync(r.Token, r.EventId, new EditTrackingEvent(StartsAt: start, EndsAt: end, TimeZone: zone), r.Ct);
        }

        TrackingEventDetail after = await tracking.GetEventAsync(r.Token, r.EventId, r.Ct);
        if (after.StartsAt.UtcDateTime != start.UtcDateTime) throw new StepFailure("Tracking does not show the new start time. Retry the failed part.");
        AddDone(r, ["start"]);
        return new Result($"{r.Side}'s game starts {start:ddd MMM d, HH:mm} UTC");
    }

    // ── Update: unit names (#1066, T5) ──────────────────────────────────────────────────────────

    private async Task<Result> RenameUnitsAsync(Run r)
    {
        UpdateRequest req = JsonSerializer.Deserialize<UpdateRequest>(r.Job.UpdateJson ?? "{}", Web) ?? new([], []);
        SentState then = await BaselineAsync(r.Job, r.Ct);
        SentState now = await SentState.BuildAsync(db, r.Plan, then.SenderEmail, r.Ct);
        Dictionary<Guid, SentUnit> was = then.Units.ToDictionary(u => u.Id);
        Dictionary<Guid, Guid> platoonOf = await db.Squads.AsNoTracking().Where(s => s.Platoon.FactionPlanId == r.Plan.Id).ToDictionaryAsync(s => s.Id, s => s.PlatoonId, r.Ct);

        // Only units the leader ticked and that were renamed. Platoons first: a squad is found under its platoon's OLD name.
        List<(SentUnit Old, SentUnit New)> renames = [.. now.Units
            .Where(u => req.Keys.Contains($"unit:{u.Id}") && was.TryGetValue(u.Id, out SentUnit? o) && o.Name != u.Name)
            .Select(u => (Old: was[u.Id], New: u)).OrderBy(x => x.Old.Kind == "Platoon" ? 0 : 1)];

        IReadOnlyList<TrackingUnit> units = await tracking.ListUnitsAsync(r.Token, r.EventId, r.Ct);
        int renamed = 0, absent = 0;
        foreach ((SentUnit old, SentUnit renamedTo) in renames)
        {
            uint? parent = null;
            if (old.Kind == "Squad")
            {
                SentUnit? platoon = platoonOf.TryGetValue(old.Id, out Guid pid) && was.TryGetValue(pid, out SentUnit? po) ? po : null;
                // The platoon may be renamed in this same update, so look for it under either name.
                SentUnit? platoonNow = platoon is null ? null : now.Units.FirstOrDefault(u => u.Id == platoon.Id);
                parent = units.FirstOrDefault(u => u.Kind == "Platoon" && u.ParentUnitWireId is null && (Same(u.Name, platoon?.Name ?? "") || Same(u.Name, platoonNow?.Name ?? "")))?.WireId;
                if (parent is null) { absent++; AddDone(r, [$"rename:{old.Id}"]); continue; }   // the platoon is not in Tracking, so neither is the squad
            }
            bool Here(string name) => units.FirstOrDefault(u => u.Kind == old.Kind && u.ParentUnitWireId == parent && Same(u.Name, name)) is not null;
            TrackingUnit? target = units.FirstOrDefault(u => u.Kind == old.Kind && u.ParentUnitWireId == parent && Same(u.Name, old.Name));
            if (target is null)
            {
                // Already renamed (a retry), or never made in Tracking (a unit is made with its first player): nothing to write.
                if (!Here(renamedTo.Name)) absent++;
                AddDone(r, [$"rename:{old.Id}"]);
                continue;
            }
            if (Here(renamedTo.Name)) throw new StepFailure($"{renamedTo.Name} already exists next to {old.Name} in Tracking. Rename one of them in Planning.");
            await tracking.RenameUnitAsync(r.Token, r.EventId, target.WireId, renamedTo.Name, r.Ct);
            renamed++;
            AddDone(r, [$"rename:{old.Id}"]);
        }

        IReadOnlyList<TrackingUnit> after = await tracking.ListUnitsAsync(r.Token, r.EventId, r.Ct);
        foreach ((SentUnit old, SentUnit renamedTo) in renames)
        {
            bool wasThere = units.Any(u => u.Kind == old.Kind && Same(u.Name, old.Name));
            if (wasThere && !after.Any(u => u.Kind == old.Kind && Same(u.Name, renamedTo.Name)))
                throw new StepFailure($"Tracking does not show the new name {renamedTo.Name}. Retry the failed part.");
        }
        return new Result($"{Count(renamed, "unit")} renamed" + (absent == 0 ? "" : $" · {absent} not in Tracking yet, so nothing to rename"));
    }

    // ── Update: the Event briefing (#1066, T1) ──────────────────────────────────────────────────

    /// <summary>
    /// The Event briefing, in the first send and in an update (#1249). It was an update-only part, so the first send
    /// skipped it with a false reason and the phones had no briefing until the leader found "Send update". The
    /// first send now sends what B01 marked "In the Event briefing", and says the real reason when it sends nothing.
    /// </summary>
    private async Task<Result> BriefingAsync(Run r)
    {
        bool update = r.Job.Kind == SendJobKinds.Update;
        List<InfoSection> marked = await db.InfoSections.AsNoTracking().Include(s => s.Attachments)
            .Where(s => s.FactionPlanId == r.Plan.Id && s.InTracking && s.PublishedAudience != BriefingAudience.CoLeaders)
            .OrderBy(s => s.Order).ToListAsync(r.Ct);
        // The same sections the baseline counts (published, marked for Tracking, never "co-leaders only").
        List<InfoSection> sections = [.. marked.Where(s => s.PublishedAt != null)];

        if (!update)
        {
            if (sections.Count == 0)
                return new Result(marked.Count == 0
                    ? "No section is marked \"In the Event briefing\". Mark one in the briefing editor, then send an update."
                    : $"{Count(marked.Count, "section")} marked \"In the Event briefing\" but not published. Publish {(marked.Count == 1 ? "it" : "them")}, then send an update.", Skipped: true);
            // An older Tracking has no briefing route. That must not stop the first send: say so and let an update carry it later.
            if ((await tracking.ReadMetaAsync(r.Ct)) is { } m && !m.Features.Contains(TrackingFeatures.Briefing, StringComparer.OrdinalIgnoreCase))
                return new Result("BLUFOR Tracking does not have the Event briefing yet. Send an update when it does.", Skipped: true);
        }

        // Tracking takes ONE list of files for the whole version, with no audience on a file. A file on a leaders-only
        // section would therefore reach every player, so only files on sections for everyone are sent.
        List<InfoSectionAttachment> wanted = [.. sections.Where(s => s.PublishedAudience == BriefingAudience.Everyone).SelectMany(s => s.Attachments)];
        int held = sections.Where(s => s.PublishedAudience != BriefingAudience.Everyone).Sum(s => s.Attachments.Count);
        List<Guid> fileIds = [];
        foreach (InfoSectionAttachment a in wanted)
        {
            await using Stream stream = files.OpenRead(a.R2Key) ?? throw new StepFailure($"The file {a.FriendlyName} is missing in Planning. Upload it again in the briefing editor.");
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms, r.Ct);
            TrackingBriefingFile up = await tracking.UploadBriefingFileAsync(r.Token, r.EventId, a.FriendlyName, a.ContentType, ms.ToArray(), r.Ct);
            fileIds.Add(up.Id);
        }

        List<BriefingSection> send = [.. sections.Select(s => new BriefingSection(s.PublishedTitle ?? s.Title, s.PublishedBodyMarkdown ?? "", s.PublishedAudience == BriefingAudience.Leaders ? "leaders" : "all"))];
        TrackingBriefingVersion v = await tracking.PutBriefingAsync(r.Token, r.EventId, send, fileIds, r.Ct);
        if (update) AddDone(r, [SendUpdatePlan.AreaBriefing]);
        return new Result($"Event briefing version {v.Version}: {Count(send.Count, "section")}, {Count(fileIds.Count, "file")}"
            + (held == 0 ? "" : $" · {Count(held, "file")} on leaders-only sections stay in Planning"));
    }

    private async Task<Result> RosterUpdateAsync(Run r)
    {
        UpdateRequest req = JsonSerializer.Deserialize<UpdateRequest>(r.Job.UpdateJson ?? "{}", Web) ?? new([], []);
        SentState then = await BaselineAsync(r.Job, r.Ct);
        SentState now = await SentState.BuildAsync(db, r.Plan, then.SenderEmail, r.Ct);

        // A tick for a change that has gone since the leader looked (they put it back) has nothing to send.
        HashSet<string> current = SendDiff.Compute(then, now, r.Side).Select(c => c.Key).ToHashSet();
        List<string> keys = [.. req.Keys.Where(current.Contains)];

        // Tracking's roster is read FIRST, now, not when the leader looked: a marshal may have moved someone since.
        IReadOnlyList<TrackingMember> roster = await TrackingUnitLabels.ReadRosterAsync(tracking, r.Token, r.EventId, r.Ct);
        // T11: use the role route when /meta lists it. If /meta cannot be read, take the import, which every Tracking has.
        bool roleRoute = (await tracking.ReadMetaAsync(r.Ct))?.Features.Contains(TrackingFeatures.MembersRole, StringComparer.OrdinalIgnoreCase) == true;
        UpdateActions plan = SendUpdatePlan.Compute(then, now, roster, r.Job.SenderWireId is { } w ? (uint)w : null, keys, req.Choices, roleRoute);

        foreach (RoleChange rc in plan.Roles)
            await tracking.SetMemberRoleAsync(r.Token, r.EventId, rc.Wire, rc.Role, r.Ct);
        // A person a leader put back (#1291): out of the removed state first, then their row sets unit, callsign and role.
        foreach (uint wire in plan.Restores.Select(x => x.Wire))
        {
            try { await tracking.UnrevokeMemberAsync(r.Token, r.EventId, wire, r.Ct); }
            catch (TrackingApiException ex) when (ex.Status == 409) { /* not removed any more: Tracking agrees */ }
        }
        if (plan.Rows.Count > 0)
        {
            TrackingRosterResult result = await tracking.ImportRosterAsync(r.Token, r.EventId, plan.Rows.ToList(), r.Ct);
            if (result.Errors.Count > 0)
                throw new StepFailure($"Tracking would not take {result.Errors.Count} of {plan.Rows.Count} changes: {result.Errors[0].Issue}. The others are in; retry after fixing it.");
        }
        foreach (uint wire in plan.Revokes.Select(x => x.Wire))
        {
            try { await tracking.RevokeMemberAsync(r.Token, r.EventId, wire, "Removed by a leader in BLUFOR Planning", r.Ct); }
            catch (TrackingApiException ex) when (ex.Status == 409) { /* already revoked: Tracking agrees */ }
        }

        // Read it back: every row says what was asked, and every removal is revoked.
        IReadOnlyList<TrackingMember> after = await TrackingUnitLabels.ReadRosterAsync(tracking, r.Token, r.EventId, r.Ct);
        foreach (TrackingRosterRow row in plan.Rows)
        {
            TrackingMember? m = after.FirstOrDefault(x => string.Equals(x.Email, row.Email, StringComparison.OrdinalIgnoreCase));
            if (m is null || m.Revoked || !string.Equals(m.Callsign, row.Callsign, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(m.Unit ?? "", row.Unit ?? "", StringComparison.OrdinalIgnoreCase) || !string.Equals(m.Role, row.Role, StringComparison.OrdinalIgnoreCase))
                throw new StepFailure($"Tracking does not show the change for {row.Callsign}. Retry the failed part.");
        }
        foreach (RoleChange rc in plan.Roles)
            if (!after.Any(m => m.WireId == rc.Wire && !m.Revoked && string.Equals(m.Role, rc.Role, StringComparison.OrdinalIgnoreCase)))
                throw new StepFailure($"Tracking does not show the new role for {rc.Callsign}. Retry the failed part.");
        foreach ((uint wire, string callsign) in plan.Revokes)
            if (!after.Any(m => m.WireId == wire && m.Revoked))
                throw new StepFailure($"Tracking does not show {callsign} as removed. Retry the failed part.");

        AddDone(r, plan.Done);

        string held = plan.Held.Count == 0 ? "" : $" · {Count(plan.Held.Count, "move")} kept as Tracking has it until you choose";
        return new Result($"{Count(plan.Rows.Count + plan.Roles.Count, "player")} changed · {Count(plan.Revokes.Count, "player")} removed{(plan.Restores.Count == 0 ? "" : $" · {Count(plan.Restores.Count, "player")} added back")}{held}" + (plan.Notes.Count == 0 ? "" : $" · {plan.Notes[0]}"));
    }

    // ── 1. The game, and the co-leaders ─────────────────────────────────────────────────────────

    /// <summary>
    /// The end time and zone to send (T2), or nulls. Only when Tracking's /meta lists <c>events.endsAtTimeZone</c>:
    /// an older Tracking ignores or rejects fields it does not know, and Planning keeps the end time itself then.
    /// An unreachable /meta counts as "not listed", so the send goes ahead without the end rather than failing for it.
    /// </summary>
    private async Task<(DateTimeOffset? EndsAt, string? Zone)> EndAndZoneAsync(Run r, DateTimeOffset start)
    {
        if (!await meta.SupportsAsync(TrackingFeatures.EndsAtTimeZone, r.Ct)) return (null, null);
        DateTimeOffset? end = TrackingSendPlan.EndUtc(r.Plan.EndsOn, r.Plan.EndsAtTime, r.Plan.TimeZone, start);
        return end is null ? (null, null) : (end, r.Plan.TimeZone);
    }

    private async Task<Result> GameAsync(Run r)
    {
        string name = TrackingSendPlan.GameName(r.Plan.EventName, r.Side);
        if (r.Job.TrackingEventId is null)
        {
            IReadOnlyList<TrackingMine> mine = await tracking.GetMineAsync(r.Token, false, r.Ct);
            if (r.Job.TargetGameId is { } target)
            {
                // The plan's start first: a plan with no start is refused before Planning takes the game.
                DateTimeOffset start = TrackingSendPlan.StartUtc(r.Plan.StartsOn, r.Plan.StartsAtTime, r.Plan.TimeZone)
                    ?? throw new StepFailure("The start date, time and time zone are not all set.");
                TrackingMine g = mine.FirstOrDefault(x => x.Id == target && x.OwnerIsMe && x.State != "Ended")
                    ?? throw new StepFailure("That Tracking game is not yours, or it has ended. Choose another game or send into a new one.");
                r.Job.TrackingEventId = g.Id;
                r.Job.SenderWireId = (int)g.MyWireId;
                log.LogInformation("Send job {JobId} game: owned game adopted", r.Job.Id);
                await SetLinkAsync(r);
                await OwnedGameTimesAsync(r, start);
            }
            else
            {
                DateTimeOffset start = TrackingSendPlan.StartUtc(r.Plan.StartsOn, r.Plan.StartsAtTime, r.Plan.TimeZone)
                    ?? throw new StepFailure("The start date, time and time zone are not all set.");
                var known = JsonSerializer.Deserialize<HashSet<Guid>>(r.Job.KnownGamesJson) ?? [];
                // A game this send made whose answer was lost: owned, same name and start, not there when the send began.
                List<TrackingMine> adopt = mine.Where(x => x.OwnerIsMe && !known.Contains(x.Id) && x.Name == name && x.StartsAt.UtcDateTime == start.UtcDateTime).ToList();
                if (adopt.Count > 1)
                    throw new StepFailure($"Tracking has {adopt.Count} games named \"{name}\" that this send may have made. Delete the extra ones in Tracking, then retry.");
                if (adopt.Count == 1)
                {
                    r.Job.TrackingEventId = adopt[0].Id;
                    r.Job.SenderWireId = (int)adopt[0].MyWireId;
                    await SetLinkAsync(r);
                }
                else
                {
                    string? callsign = await db.EventPlayers.AsNoTracking()
                        .Where(p => p.FactionPlanId == r.Plan.Id && p.AccountId == r.Job.SenderAccountId && p.Callsign != null)
                        .Select(p => p.Callsign).FirstOrDefaultAsync(r.Ct);
                    if (callsign is not null && TrackingCaps.Callsign("callsign", callsign) is not null) callsign = null;
                    (DateTimeOffset? endsAt, string? zone) = await EndAndZoneAsync(r, start);
                    TrackingEventCreated made = await tracking.CreateEventAsync(r.Token,
                        new CreateTrackingEvent(name, r.Plan.FieldName, start, 1, r.Plan.CenterLatE7, r.Plan.CenterLonE7, callsign,
                            endsAt, zone, await PlanningLinkAsync(r)), r.Ct);
                    r.Job.TrackingEventId = made.Id;
                    r.Job.SenderWireId = (int)made.MyWireId;
                }
            }
            // Saved at once: from here every part writes into this game, and a restart must find it.
            await db.SaveChangesAsync(r.Ct);
        }

        // Co-leaders, only for a confirmed email (Q18): the sender is already the owner and is never re-imported.
        List<(string Email, string Callsign)> coLeaders = await CoLeadersAsync(r);
        if (coLeaders.Count > 0)
        {
            // Through the same merge as the players (#1269): Tracking's import overwrites role, callsign and unit
            // for an email it has, so a co-leader already in an owned game at Marshal, or with a callsign and
            // unit of their own, would be lowered and wiped by a bare row. The merge keeps all three.
            TrackingSendPlan.RosterMerge merge = TrackingSendPlan.MergeRoster(SendRosterRows.CoLeaderRows(coLeaders),
                await TrackingUnitLabels.ReadRosterAsync(tracking, r.Token, r.EventId, r.Ct), r.Job.SenderWireId is { } sw ? (uint)sw : null, keepNameAndUnitOnHigherRole: true);
            if (merge.ToSend.Count > 0)
            {
                TrackingRosterResult result = await tracking.ImportRosterAsync(r.Token, r.EventId, merge.ToSend, r.Ct);
                if (result.Errors.Count > 0)
                    throw new StepFailure($"Tracking would not take {result.Errors.Count} co-leader(s): {result.Errors[0].Issue}");
            }
            log.LogInformation("Send job {JobId} game: {Leaders} leader(s) to add, {Imported} imported, plan owner listed {OwnerListed}",
                r.Job.Id, coLeaders.Count, merge.ToSend.Count, await OwnerListedAsync(r));
        }

        // Read it back.
        TrackingEventDetail game = await tracking.GetEventAsync(r.Token, r.EventId, r.Ct);
        if (r.Job.TargetGameId is null && game.Name != name) throw new StepFailure("Tracking shows the game under another name than the one sent.");
        foreach ((string email, _) in coLeaders)
            if (!game.Members.Any(m => string.Equals(m.Email, email, StringComparison.OrdinalIgnoreCase) && TrackingSendPlan.AtLeastFactionLeader(m.Role)))
                throw new StepFailure("A co-leader is not in Tracking's game as a Faction leader.");

        string who = coLeaders.Count == 0 ? "you" : $"you and {string.Join(", ", coLeaders.Select(c => c.Callsign))}";
        return new Result($"{name}; {who} added");
    }

    /* THE LINK BACK TO THE PLAN (T3). It is sent only when Tracking's /meta lists events.planningLink: an
     * older Tracking would ignore or refuse the fields, and a send must not fail for a link. Not being able
     * to ask /meta counts as "no", as for the other gated features. The URL is built from the configured
     * public address, never the request's host, and is dropped unless it starts with the one prefix Tracking
     * accepts (a dev or test address does not, so it never reaches a real Tracking). */
    private async Task<TrackingPlanningLink?> PlanningLinkAsync(Run r)
    {
        TrackingMetaAnswer? answer = await tracking.ReadMetaAsync(r.Ct);
        if (answer is null || !answer.Features.Contains(TrackingFeatures.PlanningLink, StringComparer.OrdinalIgnoreCase)) return null;
        string url = PublicUrls.PlanPage(PublicUrls.PlanBase(config), r.Plan.Id);
        if (!url.StartsWith(TrackingCaps.PlanningUrlPrefix, StringComparison.Ordinal)) return null;
        string side = (r.Plan.ShortName ?? r.Plan.SideName).Trim();
        string eventName = r.Plan.EventName.Trim();
        /* THE EVENT ID IS SHARED BY BOTH SIDES (M3 review M1). Tracking's Games list groups by it (G10). Two sides of one
         * field event are two plans with two ids, so the plan id would leave every group with one game. A path A plan
         * has no field event and keeps its own id. The URL stays the side's own plan page, which that side can open. */
        return new TrackingPlanningLink(r.Plan.FieldEventId ?? r.Plan.Id, url,
            side[..Math.Min(side.Length, TrackingCaps.PlanningSideMax)], eventName[..Math.Min(eventName.Length, TrackingCaps.PlanningEventNameMax)]);
    }

    /// <summary>
    /// A game the sender owns already (Q23) takes the plan's start, end and zone, the same as a new game (#1384, G09 row 1).
    /// It kept its own start before, and no end and no zone, so Tracking and Planning showed different days. The write is
    /// the start-move update's own route (<c>PUT /events/{id}</c>), and the answer is read back. A retry finds the times
    /// set and writes nothing. The end and the zone go only when Tracking's /meta lists them, as for a new game.
    /// </summary>
    private async Task OwnedGameTimesAsync(Run r, DateTimeOffset start)
    {
        (DateTimeOffset? end, string? zone) = await EndAndZoneAsync(r, start);
        TrackingEventDetail now = await tracking.GetEventAsync(r.Token, r.EventId, r.Ct);
        bool same = now.StartsAt.UtcDateTime == start.UtcDateTime
            && (end is null || now.EndsAt?.UtcDateTime == end.Value.UtcDateTime)
            && (zone is null || now.TimeZone == zone);
        if (same)
        {
            log.LogInformation("Send job {JobId} game: owned game times already match", r.Job.Id);
            return;
        }
        var times = new EditTrackingEvent(StartsAt: start, EndsAt: end, TimeZone: zone);
        await tracking.EditEventAsync(r.Token, r.EventId, times, r.Ct);
        TrackingEventDetail after = await tracking.GetEventAsync(r.Token, r.EventId, r.Ct);
        string? wrong = after.StartsAt.UtcDateTime != start.UtcDateTime ? "start"
            : end is { } e && after.EndsAt?.UtcDateTime != e.UtcDateTime ? "end"
            : zone is not null && after.TimeZone != zone ? "zone"
            : null;
        if (wrong is not null)
        {
            log.LogWarning("Send job {JobId} game: owned game times did not read back (code ownedTimes.{Field})", r.Job.Id, wrong);
            throw new StepFailure($"Tracking does not show the plan's {(wrong == "zone" ? "time zone" : wrong + " time")} on the game. Retry the failed part.");
        }
        log.LogInformation("Send job {JobId} game: owned game times set (start, end {EndSent}, zone {ZoneSent})", r.Job.Id, end is not null, zone is not null);
    }

    /// <summary>A game that already exists (chosen, or made by an earlier try of this send) gets the link by one edit.</summary>
    private async Task SetLinkAsync(Run r)
    {
        if (await PlanningLinkAsync(r) is { } link) await tracking.EditEventAsync(r.Token, r.EventId, new EditTrackingEvent(Link: link), r.Ct);
    }

    /// <summary>For the log: true when the plan owner is not the sender, so the owner is in the leader list (#1383).</summary>
    private Task<bool> OwnerListedAsync(Run r) =>
        db.FactionStaff.AsNoTracking().AnyAsync(s => s.FactionPlanId == r.Plan.Id && s.Role == StaffRole.Owner && s.AccountId != r.Job.SenderAccountId, r.Ct);

    /// <summary>A short code for a failed part, for the log: the kind and Tracking's status. Never the message, which can carry a name.</summary>
    private static string FailureCode(Exception ex) => ex switch
    {
        TrackingApiException a => $"tracking.{a.Status}",
        TrackingUnavailableException => "tracking.unavailable",
        TrackingFeatureMissingException => "tracking.featureMissing",
        TrackingCapException => "tracking.cap",
        StepFailure => "step.failure",
        _ => ex.GetType().Name,
    };

    private async Task<List<(string Email, string Callsign)>> CoLeadersAsync(Run r)
    {
        string? senderEmail = await db.Accounts.AsNoTracking().Where(a => a.Id == r.Job.SenderAccountId).Select(a => a.Email).FirstOrDefaultAsync(r.Ct);
        return [.. (await SendRosterRows.CoLeadersAsync(db, r.Plan.Id, r.Job.SenderAccountId, senderEmail, r.Ct)).Select(c => (c.Email, c.Callsign))];
    }

    // ── 2. Units, then the roster ───────────────────────────────────────────────────────────────

    private async Task<Result> UnitsAsync(Run r)
    {
        List<Platoon> platoons = await db.Platoons.AsNoTracking().Include(p => p.Squads).Where(p => p.FactionPlanId == r.Plan.Id)
            .OrderBy(p => p.Order).ToListAsync(r.Ct);
        foreach (Platoon p in platoons)
        {
            if (p.Name.Trim().Length > 0 && platoons.Count(o => Same(o.Name, p.Name)) > 1)
                throw new StepFailure($"Two platoons are called \"{p.Name}\". Tracking would merge them. Rename one.");
            foreach (Squad s in p.Squads)
                if (p.Squads.Count(o => Same(o.Name, s.Name)) > 1)
                    throw new StepFailure($"Two squads in {p.Name} are called \"{s.Name}\". Tracking would merge them. Rename one.");
        }

        // Read first, write only what is missing. A unit is the same when its kind, parent and name match.
        List<TrackingUnit> units = [.. await tracking.ListUnitsAsync(r.Token, r.EventId, r.Ct)];
        foreach (Platoon p in platoons)
        {
            TrackingUnit? tp = units.FirstOrDefault(u => u.Kind == "Platoon" && u.ParentUnitWireId is null && Same(u.Name, p.Name));
            if (tp is null) units.Add(tp = await tracking.AddUnitAsync(r.Token, r.EventId, p.Name, "Platoon", null, r.Ct));
            foreach (Squad s in p.Squads.OrderBy(x => x.Order))
                if (!units.Any(u => u.Kind == "Squad" && u.ParentUnitWireId == tp.WireId && Same(u.Name, s.Name)))
                    units.Add(await tracking.AddUnitAsync(r.Token, r.EventId, s.Name, "Squad", tp.WireId, r.Ct));
        }

        // The roster. Tracking builds nothing new from the labels: every unit they name is already there.
        (List<TrackingRosterRow> wanted, int leaders) = await PlayerRowsAsync(r);
        // Merged with who is in the game already (Q23), by the same function G01's preview counts with: only
        // new and changed rows go, nobody is lowered, and the owner's row never goes.
        TrackingSendPlan.RosterMerge merge = TrackingSendPlan.MergeRoster(wanted,
            await TrackingUnitLabels.ReadRosterAsync(tracking, r.Token, r.EventId, r.Ct), r.Job.SenderWireId is { } sw ? (uint)sw : null);
        List<TrackingRosterRow> rows = [.. merge.All];
        if (merge.ToSend.Count > 0)
        {
            TrackingRosterResult result = await tracking.ImportRosterAsync(r.Token, r.EventId, merge.ToSend, r.Ct);
            if (result.Errors.Count > 0)
                throw new StepFailure($"Tracking would not take {result.Errors.Count} of {merge.ToSend.Count} players: {result.Errors[0].Issue}. The others are in; retry after fixing it.");
        }

        // Read it back: every unit, and every player.
        IReadOnlyList<TrackingUnit> after = await tracking.ListUnitsAsync(r.Token, r.EventId, r.Ct);
        foreach (Platoon p in platoons)
        {
            TrackingUnit? tp = after.FirstOrDefault(u => u.Kind == "Platoon" && u.ParentUnitWireId is null && Same(u.Name, p.Name));
            if (tp is null || p.Squads.Any(s => !after.Any(u => u.Kind == "Squad" && u.ParentUnitWireId == tp.WireId && Same(u.Name, s.Name))))
                throw new StepFailure($"Tracking does not show every unit of {p.Name}.");
        }
        IReadOnlyList<TrackingMember> roster = await TrackingUnitLabels.ReadRosterAsync(tracking, r.Token, r.EventId, r.Ct);
        int missing = rows.Count(row => !roster.Any(m => string.Equals(m.Email, row.Email, StringComparison.OrdinalIgnoreCase)));
        if (missing > 0) throw new StepFailure($"Tracking does not show {missing} of the {rows.Count} players. Retry the failed part.");

        int squadCount = platoons.Sum(p => p.Squads.Count);
        return new Result($"{Count(platoons.Count, "platoon")}, {Count(squadCount, "squad")} · {Count(rows.Count, "player")}");
    }

    /// <summary>The rows for the people on the side (<see cref="SendRosterRows"/>); a callsign Tracking would refuse stops the part.</summary>
    private async Task<(List<TrackingRosterRow> Rows, int Leaders)> PlayerRowsAsync(Run r)
    {
        (List<TrackingRosterRow> rows, List<string> problems) = await SendRosterRows.BuildAsync(db, r.Plan.Id, r.Sender.Email, r.Ct);
        if (problems.Count > 0) throw new StepFailure($"{problems[0]} Fix the callsign, then retry.");
        return (rows, rows.Count(x => x.Role != "Soldier"));
    }

    // ── 3. The map: AO, grid, base layer ────────────────────────────────────────────────────────

    private async Task<Result> MapAsync(Run r)
    {
        FactionPlan p = r.Plan;
        if (p.AoBoundaryGeoJson is null) throw new StepFailure("The AO is not drawn.");
        JsonElement boundary = JsonDocument.Parse(p.AoBoundaryGeoJson).RootElement.Clone();
        await tracking.SetBoundaryAsync(r.Token, r.EventId, boundary, r.Ct);
        await tracking.SetGridAsync(r.Token, r.EventId, new TrackingGrid(p.GridMode.ToString(), p.GridCellMeters, p.GridOriginLatE7, p.GridOriginLonE7,
            p.GridLabelPlacement.ToString(), p.GridLabelSize.ToString(), p.GridLineWidthPx, p.GridLineOpacityPct, p.GridLineColor), r.Ct);

        // Satellite is the default and needs nothing; the leader's own tiles are set, and a game that had other tiles is cleared.
        TrackingAoConfig now = await tracking.GetAoConfigAsync(r.Token, r.EventId, r.Ct);
        if (p.BasemapJson is not null)
        {
            EventBasemapDto b = JsonSerializer.Deserialize<EventBasemapDto>(p.BasemapJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            // The leader attested the imagery when they saved it in Planning (MapService refuses it otherwise).
            await tracking.SetBasemapAsync(r.Token, r.EventId, new TrackingBasemap(b.Name, b.TileUrl, b.Attribution, b.MinZoom, b.MaxZoom, true), r.Ct);
        }
        else if (now.Basemap is not null) await tracking.SetBasemapAsync(r.Token, r.EventId, null, r.Ct);

        TrackingAoConfig after = await tracking.GetAoConfigAsync(r.Token, r.EventId, r.Ct);
        if (after.Boundary is not { } shown || !TrackingSendPlan.SamePolygon(shown, boundary)) throw new StepFailure("Tracking does not show the AO that was sent.");
        if (!string.Equals(after.Grid.Mode, p.GridMode.ToString(), StringComparison.OrdinalIgnoreCase) || after.Grid.CellMeters != p.GridCellMeters)
            throw new StepFailure("Tracking does not show the grid that was sent.");
        if ((p.BasemapJson is null) != (after.Basemap is null)) throw new StepFailure("Tracking does not show the base layer that was sent.");

        return new Result($"From your map, set in {r.Side}'s game");
    }

    // ── 4. Points and zones ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The points part. The first send writes every point and zone. An update writes ONLY the ticked ones that are new by id
    /// (#1291): Tracking cannot edit or remove a point, so a point a leader moved in Planning (greyed on the list) would be
    /// created again beside the old one. Only what was written and read back is settled, so a greyed or held row stays on the list.
    /// </summary>
    private async Task<Result> PointsStepAsync(Run r)
    {
        if (r.Job.Kind != SendJobKinds.Update) return await PointsAsync(r, null, null);
        UpdateRequest req = JsonSerializer.Deserialize<UpdateRequest>(r.Job.UpdateJson ?? "{}", Web) ?? new([], []);
        SentState then = await BaselineAsync(r.Job, r.Ct);
        HashSet<Guid> known = [.. then.Points.Select(p => p.Id), .. then.Zones.Select(z => z.Id)];
        HashSet<Guid> only = [.. req.Keys.Where(k => SendUpdatePlan.Split(k).Kind is "point" or "zone")
            .Select(k => Guid.TryParse(SendUpdatePlan.Split(k).Who, out Guid id) ? id : Guid.Empty).Where(id => id != Guid.Empty && !known.Contains(id))];
        var settled = new List<string>();
        Result result = await PointsAsync(r, only, settled);
        AddDone(r, settled);
        return result;
    }

    private async Task<Result> PointsAsync(Run r, HashSet<Guid>? only, List<string>? settled)
    {
        List<Platoon> platoons = await db.Platoons.AsNoTracking().Include(p => p.Squads).Where(p => p.FactionPlanId == r.Plan.Id).ToListAsync(r.Ct);
        IReadOnlyList<TrackingUnit> units = await tracking.ListUnitsAsync(r.Token, r.EventId, r.Ct);
        Dictionary<Guid, uint> wire = UnitWires(units, platoons);
        IReadOnlyList<TrackingMember> roster = await TrackingUnitLabels.ReadRosterAsync(tracking, r.Token, r.EventId, r.Ct);

        // LEADERS-ONLY NEVER GOES: dropped here, before anything else looks at the list.
        List<MapPoi> pois = await db.MapPois.AsNoTracking().Where(x => x.FactionPlanId == r.Plan.Id && !x.LeadersOnly && !x.Retracted).OrderBy(x => x.WireId).ToListAsync(r.Ct);
        List<MapZone> zones = await db.MapZones.AsNoTracking().Where(x => x.FactionPlanId == r.Plan.Id && !x.LeadersOnly).OrderBy(x => x.CreatedAt).ToListAsync(r.Ct);
        if (only is not null) { pois = [.. pois.Where(x => only.Contains(x.Id))]; zones = [.. zones.Where(x => only.Contains(x.Id))]; }

        int sentPoints = 0, heldPoints = 0;
        foreach (var group in pois.GroupBy(p => (p.AudienceScope, p.AudienceUnitId)))
        {
            (AudienceScope scope, Guid? unitId) = group.Key;
            uint? unitWire = null;
            if (scope != AudienceScope.Faction)
            {
                if (unitId is not { } uid || !wire.TryGetValue(uid, out uint w)) { heldPoints += group.Count(); continue; }
                unitWire = w;
            }
            // Tracking lists points AS a member, filtered by who may see them. The sender may view as anyone; a point for
            // a platoon is read back as one of its members. A unit with nobody in it cannot be read, so its points are not sent.
            uint? viewer = scope == AudienceScope.Faction ? r.SenderWire : ViewerFor(unitWire!.Value, units, roster);
            if (viewer is null) { heldPoints += group.Count(); continue; }

            string audience = scope.ToString();
            List<TrackingPoi> existing = [.. (await tracking.ListPoisAsync(r.Token, r.EventId, viewer.Value, r.Ct)).Pois
                .Where(p => string.Equals(p.Audience.Scope, audience, StringComparison.OrdinalIgnoreCase) && p.Audience.UnitWireId == unitWire)];
            foreach (MapPoi p in group)
            {
                if (!existing.Any(e => SamePoi(e, p)))
                    existing.Add(await tracking.CreatePoiAsync(r.Token, r.EventId, new CreateTrackingPoi(p.Icon.ToString(), p.Color, p.LatE7, p.LonE7, p.RadiusM,
                        audience, unitWire, p.IsObjective, p.ExpireT, r.SenderWire, p.Name, p.Affiliation.ToString()), r.Ct));
                sentPoints++;
            }
            // Read it back.
            List<TrackingPoi> shown = [.. (await tracking.ListPoisAsync(r.Token, r.EventId, viewer.Value, r.Ct)).Pois
                .Where(p => string.Equals(p.Audience.Scope, audience, StringComparison.OrdinalIgnoreCase) && p.Audience.UnitWireId == unitWire)];
            if (group.Any(p => !shown.Any(e => SamePoi(e, p)))) throw new StepFailure("Tracking does not show every point that was sent.");
            settled?.AddRange(group.Select(p => $"point:{p.Id}"));
        }

        // Zones have no audience in Tracking: one for a platoon or squad would show to everybody, so only the side's own go.
        List<MapZone> toSend = zones.Where(z => z.AudienceScope == AudienceScope.Faction).ToList();
        int heldZones = zones.Count - toSend.Count;
        List<TrackingZone> have = [.. (await tracking.ListZonesAsync(r.Token, r.EventId, r.Ct)).Zones];
        foreach (MapZone z in toSend)
        {
            JsonElement poly = JsonDocument.Parse(z.PolygonJson).RootElement.Clone();
            if (!have.Any(h => SameZone(h, z, poly)))
                have.Add(await tracking.CreateZoneAsync(r.Token, r.EventId, new CreateTrackingZone(z.Type.ToString(), poly, z.FillColorRgb, z.FillOpacityPct, z.Label), r.Ct));
        }
        List<TrackingZone> zonesShown = [.. (await tracking.ListZonesAsync(r.Token, r.EventId, r.Ct)).Zones];
        foreach (MapZone z in toSend)
            if (!zonesShown.Any(h => SameZone(h, z, JsonDocument.Parse(z.PolygonJson).RootElement)))
                throw new StepFailure("Tracking does not show every zone that was sent.");
        settled?.AddRange(toSend.Select(z => $"zone:{z.Id}"));

        string held = heldPoints + heldZones == 0 ? "" : $" ({heldPoints + heldZones} held back: {(heldPoints > 0 ? "points for a unit nobody is in" : "")}{(heldPoints > 0 && heldZones > 0 ? ", " : "")}{(heldZones > 0 ? "zones for one platoon or squad" : "")})";
        return new Result($"{Count(sentPoints, "point")}, {Count(toSend.Count, "zone")}{held}");
    }

    private static bool SamePoi(TrackingPoi t, MapPoi p) =>
        string.Equals(t.Icon, p.Icon.ToString(), StringComparison.OrdinalIgnoreCase) && t.LatE7 == p.LatE7 && t.LonE7 == p.LonE7 && t.RadiusM == p.RadiusM
        && string.Equals(t.Name ?? "", p.Name ?? "", StringComparison.Ordinal) && t.Objective == (p.IsObjective || p.Icon == IconType.Objective);

    private static bool SameZone(TrackingZone t, MapZone z, JsonElement poly) =>
        string.Equals(t.Type, z.Type.ToString(), StringComparison.OrdinalIgnoreCase) && (t.Label ?? "") == (z.Label ?? "") && TrackingSendPlan.SamePolygon(t.Polygon, poly);

    /// <summary>Planning's unit ids to Tracking's wire ids, by matching names as Tracking's roster import does.</summary>
    private static Dictionary<Guid, uint> UnitWires(IReadOnlyList<TrackingUnit> units, List<Platoon> platoons)
    {
        var map = new Dictionary<Guid, uint>();
        foreach (Platoon p in platoons)
        {
            TrackingUnit? tp = units.FirstOrDefault(u => u.Kind == "Platoon" && u.ParentUnitWireId is null && Same(u.Name, p.Name));
            if (tp is null) continue;
            map[p.Id] = tp.WireId;
            foreach (Squad s in p.Squads)
                if (units.FirstOrDefault(u => u.Kind == "Squad" && u.ParentUnitWireId == tp.WireId && Same(u.Name, s.Name)) is { } ts) map[s.Id] = ts.WireId;
        }
        return map;
    }

    /// <summary>Somebody who sees a unit's points: a member of that unit or of a squad under it.</summary>
    private static uint? ViewerFor(uint unitWire, IReadOnlyList<TrackingUnit> units, IReadOnlyList<TrackingMember> roster)
    {
        HashSet<uint> inside = [unitWire, .. units.Where(u => u.ParentUnitWireId == unitWire).Select(u => u.WireId)];
        return roster.Where(m => m.Kind == "Player" && !m.Revoked && m.UnitWireId is { } w && inside.Contains(w)).Select(m => (uint?)m.WireId).FirstOrDefault();
    }

    // ── 5. The first order ──────────────────────────────────────────────────────────────────────

    private async Task<Result> FirstOrderAsync(Run r)
    {
        // The client id is Tracking's idempotency key for orders: a repeat answers with the order it has.
        string text = TrackingSendPlan.FirstOrderText(PublicUrls.HelpDownloadMap(config));
        TrackingOrder order = await tracking.CreateOrderAsync(r.Token, r.EventId,
            new CreateTrackingOrder(text, "Faction", null, r.SenderWire, null, 0, $"send-{r.Job.Id:N}-first-order"), r.Ct);
        // Only the lead line is compared: a retry after the base URL changed answers with the first text, and that is still our order.
        if (order.WireId == 0 || !order.Text.StartsWith(TrackingSendPlan.FirstOrderLead, StringComparison.Ordinal)) throw new StepFailure("Tracking did not return the first order.");
        return new Result("The first order is in.");
    }

    // ── 6. The walk-up code, then our email ─────────────────────────────────────────────────────

    /// <summary>
    /// LAST, and only when every earlier part is Done or Skipped (Skipped is a part with nothing to send,
    /// like a briefing with no sections). A player who gets "your side is in Tracking" while the map or the
    /// roster is missing opens the app and finds half a game. The job loop already stops at the first
    /// failed part; this check is the same rule written where an email would break it.
    ///
    /// <para>The code is made AS THE OWNER (the sender's token): Tracking will not let an issuer mint
    /// above their own role. Its size is the check's number (<see cref="SendCheckService.WalkUpUses"/>),
    /// and Tracking sets the expiry (start + 24 hours), which is read back and logged. The join link carries the
    /// code, and Tracking shows it only now, so it is kept sealed (#1271): the leader's page needs it. If the answer is lost between Tracking and us, a retry makes a second code: it is a
    /// spare, it expires with the game, and the leader can revoke it in Tracking.</para>
    /// </summary>
    private async Task<Result> EmailsAsync(Run r)
    {
        if (r.Job.Steps.Any(s => s.Key != "emails" && s.State is not (SendStepState.Done or SendStepState.Skipped)))
            throw new StepFailure("Not every part has arrived, so nobody is emailed yet.");
        if (playerEmails.StoreLinks() is null)
            throw new StepFailure("The App Store and Google Play links are not set on the server. Tell support, then retry.");

        string codeText;
        if (r.Job.JoinCodeId is null)
        {
            int roster = await db.EventPlayers.AsNoTracking().CountAsync(p => p.FactionPlanId == r.Plan.Id && p.Status == RosterStatus.OnTheSide, r.Ct);
            int uses = SendCheckService.WalkUpUses(roster);
            TrackingJoinCode code = await tracking.CreateJoinCodeAsync(r.Token, r.EventId, new CreateTrackingJoinCode("invite", uses), r.Ct);
            r.Job.JoinCodeId = code.Id;
            r.Job.JoinCodeUses = code.MaxUses;
            r.Job.JoinCodeExpiresAt = code.ExpiresAt;
            r.Job.JoinLinkCipher = string.IsNullOrWhiteSpace(code.JoinUrl) ? null : protector.SealJoinLink(r.Plan.Id, r.Job.Id, code.JoinUrl);
            await db.SaveChangesAsync(r.Ct);   // saved before the emails, so a retry does not make another
            codeText = $"walk-up code made ({code.MaxUses} uses)";
        }
        else codeText = $"walk-up code already made ({r.Job.JoinCodeUses} uses)";

        (int sent, int failed, int already) = await playerEmails.SendPendingAsync(r.Job, r.Plan, r.Sender.Email, r.Ct);
        if (failed > 0)
            throw new StepFailure($"{Count(failed, "email")} did not go out ({sent + already} did). Retry the part: players already emailed are not emailed again.");
        return new Result($"{Count(sent + already, "player")} emailed · {codeText}");
    }

    // ── Words ───────────────────────────────────────────────────────────────────────────────────

    private void Log(SendJob job, string text) =>
        db.SendLog.Add(new SendLogEntry { SendJobId = job.Id, At = clock.GetUtcNow(), Text = Clip(text, 300) });

    public static string Title(string key) => Parts.Concat(UpdateParts).First(p => p.Key == key).Title;
    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    private static string Clip(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
    private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";
}
