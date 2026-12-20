namespace MilsimPlanning.Api.Data.Entities;

/// <summary>Where a send is: waiting, running, stopped on a part that did not arrive, or finished.</summary>
public enum SendJobState
{
    Queued = 0,
    Running = 1,

    /// <summary>A part failed. The sender retries it; nothing runs until then.</summary>
    Stopped = 2,
    Done = 3,

    /// <summary>
    /// Waiting for its time (#1054). It is a LIVE job: the one-per-plan lock counts it, so nobody can start
    /// a second send while one is scheduled. Nothing runs it until the scheduler moves it to Queued.
    /// </summary>
    Scheduled = 4,
}

public static class SendJobKinds
{
    public const string Send = "send";
    public const string Update = "update";
}

public enum SendStepState { Pending = 0, Running = 1, Done = 2, Skipped = 3, Failed = 4 }

/// <summary>
/// One send of one side to BLUFOR Tracking (#1051, README steps 1 to 6): a persisted job, so a restart
/// resumes it and a retry continues it.
///
/// <para><b>ONE LIVE JOB PER PLAN.</b> The unique index on <see cref="FactionPlanId"/> counts every state
/// but <see cref="SendJobState.Done"/>. A second send cannot start while one is queued, running or
/// stopped; that is the sender lock. Two people starting at once cannot both win: the database says
/// which one did.</para>
///
/// <para>It runs AS THE SENDER, with their sealed Tracking token (#1049), because Tracking makes a
/// token's owner the game's owner. <see cref="TrackingEventId"/> is the Tracking id of the game, kept
/// as soon as the game exists; every later step writes into that game.</para>
/// </summary>
public class SendJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactionPlanId { get; set; }

    /// <summary>The sender: the owner or a co-leader who started it, and whose token it uses.</summary>
    public Guid SenderAccountId { get; set; }

    /// <summary>Null for a new game; the id of a Tracking game the sender owns, to send into it (Q23).</summary>
    public Guid? TargetGameId { get; set; }

    public Guid? TrackingEventId { get; set; }

    /// <summary>The sender's own member number in that game: 1 in a new game, theirs in an existing one.</summary>
    public int? SenderWireId { get; set; }

    /// <summary>
    /// The ids of the games the sender owned when the send started (JSON array). A game this send made but
    /// could not record (the answer was lost) is the owned game with this job's name and start that is
    /// NOT in this list, so a retry finds it instead of making a second one.
    /// </summary>
    public string KnownGamesJson { get; set; } = "[]";

    /// <summary>
    /// The walk-up code Tracking made for this game (README step 7), kept so a retry of the emails part
    /// does not make a second one. Tracking shows the code itself once, and Planning is the one that made
    /// it, so the join link (which carries the code) is kept SEALED in <see cref="JoinLinkCipher"/> (#1271)
    /// for the leader's page. It is never stored in the clear.
    /// </summary>
    public Guid? JoinCodeId { get; set; }
    public int? JoinCodeUses { get; set; }
    public DateTimeOffset? JoinCodeExpiresAt { get; set; }

    /// <summary>The walk-up join link, sealed by <c>SenderTokenProtector.SealJoinLink</c>. Null for a job that made its code before #1271.</summary>
    public string? JoinLinkCipher { get; set; }

    public SendJobState State { get; set; }

    // ── Scheduling (#1054, boards G02 and G02b) ────────────────────────────────────────────────

    /// <summary>
    /// True for "the evening before (moves with the date)": the send time is worked out from the plan's
    /// start every time it is read, so moving the event date moves the send with no code that has to
    /// remember to. False for a time the sender picked, which stays where they put it.
    /// </summary>
    public bool FollowsDate { get; set; }

    /// <summary>The time the sender picked, when <see cref="FollowsDate"/> is false.</summary>
    public DateTimeOffset? ScheduledFor { get; set; }

    /// <summary>The send time as last seen by the scheduler. A change is written to the log, so a moved date shows.</summary>
    public DateTimeOffset? DueAt { get; set; }

    /// <summary>Why a scheduled send is on hold (G02b), in words for the sender. Null while it is clear.</summary>
    public string? HoldReason { get; set; }

    /// <summary>The check row that failed (<c>tileTest</c>), or <c>sender</c> when the sender's Tracking access is missing.</summary>
    public string? HoldRow { get; set; }
    public DateTimeOffset? HoldAt { get; set; }

    /// <summary>The "reminder at 20:00 the night before" box on G02. Off unless the sender ticked it.</summary>
    public bool RemindPlayers { get; set; }
    public DateTimeOffset? ReminderSentAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>
    /// The side as this send left it in Tracking (#1064): JSON of <c>SentState</c>, written when the job is Done.
    /// "Changes since the last send" is the difference between this and the plan as it is now. Null for a job
    /// that finished before this existed, and for one that has not finished.
    /// </summary>
    public string? SentSnapshotJson { get; set; }

    /// <summary>
    /// "send" for the first send of a side, "update" for the roster changes sent after it (#1065). An update is
    /// a job like any other, so it takes the same one-live-job lock and has the same log, retry and read-back.
    /// </summary>
    public string Kind { get; set; } = SendJobKinds.Send;

    /// <summary>For an update: the changes the leader ticked and how they settled each conflict (JSON of <c>UpdateRequest</c>).</summary>
    public string? UpdateJson { get; set; }

    /// <summary>What stopped it, in words for the sender.</summary>
    public string? Error { get; set; }

    public FactionPlan FactionPlan { get; set; } = null!;
    public List<SendStep> Steps { get; set; } = [];
    public List<SendLogEntry> Log { get; set; } = [];
}

/// <summary>
/// One part of a send. The keys follow G04's rows: <c>game</c> (with the co-leaders), <c>units</c> (with
/// the roster), <c>map</c> (AO, grid and base layer), <c>points</c> (points and zones), <c>briefing</c>,
/// <c>firstOrder</c>. A step that was <see cref="SendStepState.Running"/> when the server stopped has an
/// unknown result, so it runs again: every step reads Tracking back before it writes.
/// </summary>
public class SendStep
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SendJobId { get; set; }
    public string Key { get; set; } = "";
    public int Order { get; set; }
    public SendStepState State { get; set; }

    /// <summary>What arrived, for the screen: "5 platoons, 14 squads · 164 players".</summary>
    public string? Detail { get; set; }

    /// <summary>What went wrong, in words for the sender.</summary>
    public string? Error { get; set; }

    public int Attempts { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public SendJob SendJob { get; set; } = null!;
}

/// <summary>A line of the sending log (G04): a time and a short sentence.</summary>
public class SendLogEntry
{
    /// <summary>A counting number, so the log keeps the order lines were written in even when two share a second.</summary>
    public long Id { get; set; }
    public Guid SendJobId { get; set; }
    public DateTimeOffset At { get; set; }
    public string Text { get; set; } = "";
    public SendJob SendJob { get; set; } = null!;
}

/// <summary>
/// Planning's own "your side is in BLUFOR Tracking" email to one player (#1055, review 2 M7): Tracking's
/// own invite cannot be sent to one person, has no store links, and sends nothing without a key. One
/// row for each player on a side, so "did this person get it" is a lookup and a resend is one row.
/// <see cref="SentAt"/> is set only when the mail service accepted it; <see cref="LastError"/> says why not.
/// </summary>
public class SendEmail
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactionPlanId { get; set; }
    public Guid SendJobId { get; set; }
    public Guid EventPlayerId { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
