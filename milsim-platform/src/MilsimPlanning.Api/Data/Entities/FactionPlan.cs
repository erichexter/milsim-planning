namespace MilsimPlanning.Api.Data.Entities;

/// <summary>Where a faction plan is in its life (README section 2 "Words").</summary>
/// <summary>Who is expected to run BLUFOR Tracking on a side (#1207). Stored as a number: do not reorder.</summary>
public enum TrackingRunners { EveryPlayer = 0, OnePerSquad = 1, LeadersOnly = 2 }

public enum PlanStatus { Draft = 0, Recruiting = 1, InTracking = 2, Ended = 3 }

/// <summary>
/// The root of BLUFOR Planning: one side at one event (BUILD-PLAN 1.2, path A). The event facts are
/// typed in by the faction leader (C01); nobody else needs to use BLUFOR. Replaces the old 1:1
/// Event + Faction pair. Who may do what comes from <see cref="FactionStaff"/>, the units and the
/// roster, never from a global role.
/// </summary>
public class FactionPlan
{
    public Guid Id { get; set; }

    // Event facts (C01)
    public string EventName { get; set; } = null!;
    public DateOnly? StartsOn { get; set; }
    public DateOnly? EndsOn { get; set; }
    /// <summary>IANA time zone id, from the field (C01).</summary>
    public string? TimeZone { get; set; }

    // ── Times of day (#993, board C01) ────────────────────────────────────────────────────────
    //
    // The DATE is the required fact and stays a DateOnly. These three are optional times within
    // those dates, which is what C01 draws: "Sat, Dec 12, 2026 · 09:00".
    //
    // They are separate columns rather than a change to StartsOn and EndsOn. Review 2 M11 asks only
    // for an optional gate time, and widening the two dates into instants would touch every path
    // that sorts, formats or compares a plan date, for no gain this issue needs.

    /// <summary>When the game starts on <see cref="StartsOn"/>. Local to <see cref="TimeZone"/>.</summary>
    public TimeOnly? StartsAtTime { get; set; }

    /// <summary>When it ends on <see cref="EndsOn"/>.</summary>
    public TimeOnly? EndsAtTime { get; set; }

    /// <summary>
    /// When the gate opens, on the start date. Optional, per review 2 M11: a scheduled send and the
    /// player-facing screens show a gate time, and C01 never asked for one.
    /// </summary>
    public TimeOnly? GateOpensAtTime { get; set; }
    public string? FieldName { get; set; }
    /// <summary>
    /// The field this event is held at (path B, #1087). Null for a path A side, which names its field
    /// in <see cref="FieldName"/> only. Set only by a field's staff, when they start an event there.
    /// </summary>
    public Guid? FieldId { get; set; }
    /// <summary>
    /// The field's event this side belongs to (path B, #1088): two plans, one sign-up. Null for a
    /// path A side and for a plan started at a field before #1088.
    /// </summary>
    public Guid? FieldEventId { get; set; }
    public string? EventSiteUrl { get; set; }
    public string? Description { get; set; }

    // The side (C02)
    public string SideName { get; set; } = null!;
    public string? ShortName { get; set; }
    /// <summary>Side color as #RRGGBB. BLUFOR teal by default (DS1).</summary>
    public string SideColor { get; set; } = "#2EC4B6";
    /// <summary>The opponent is only a name in path A.</summary>
    /// <summary>
    /// What the side you play against is called. "OPFOR" everywhere by default (#994, board C02).
    ///
    /// <para>C02 is explicit about what this is and is not: "The side you play against. Just a name
    /// for your briefing and map; OPFOR never sees your plan." There is no account behind it and
    /// nothing is ever sent to it.</para>
    /// </summary>
    public string OpforName { get; set; } = "OPFOR";

    /// <summary>Their color on your map and briefing. Yours is <see cref="SideColor"/>.</summary>
    public string? OpforColor { get; set; }

    /// <summary>
    /// Roughly how many they field. C02 labels it "For your briefing only", because it is the
    /// leader's own estimate and nothing in the product counts or checks it.
    /// </summary>
    public int? OpforSize { get; set; }

    /// <summary>
    /// The OPFOR leader's address, when the leader ticked "Invite the OPFOR leader to plan with
    /// BLUFOR too". Optional, and NOTHING BLOCKS ON IT.
    ///
    /// <para>This is a referral, not access: the board says "plans stay private", so that person
    /// would get their own plan and never this one. Nothing is sent yet. The address is kept so the
    /// invitation can go out when there is one to send.</para>
    /// </summary>
    public string? OpforLeaderEmail { get; set; }
    /// <summary>
    /// The side's own ceiling. The board is explicit that this is not the event's ticket count:
    /// "Your own cap. Tickets are bought from the event, not here."
    /// </summary>
    public int? Cap { get; set; }

    // ── The recruiting link (#1003, board E04) ────────────────────────────────────────────────

    /// <summary>
    /// The readable part of the join link, as in <c>/plan/join/raven-kestrel-ridge</c>.
    ///
    /// <para>Readable on purpose: it is pasted into a Facebook group and a group text, where a
    /// random string looks like spam. It is NOT a secret, so nothing is granted by holding it. What
    /// it does is start a join, and an off-list join still waits for approval.</para>
    /// </summary>
    public string? JoinSlug { get; set; }

    /// <summary>When the link stops taking joins. Null means it has no end of its own.</summary>
    public DateTimeOffset? JoinLinkClosesAt { get; set; }

    /// <summary>Set when a leader closes the link by hand, before its date.</summary>
    public DateTimeOffset? JoinLinkClosedAt { get; set; }

    /// <summary>
    /// How many times the join page was opened. The board shows "Opened 612 times", which tells a
    /// leader whether the link reached anybody before they blame the turnout.
    /// </summary>
    public int JoinLinkOpenCount { get; set; }

    /// <summary>
    /// Hold a place for somebody when the side is full. On by default: a full side with no waitlist
    /// simply turns people away, and the leader never learns there was demand.
    /// </summary>
    public bool WaitlistWhenFull { get; set; } = true;

    /// <summary>
    /// Approve a link join from somebody who is not on the imported list. ON BY DEFAULT (Q20).
    ///
    /// <para>The default is the safe direction: a public link in a Facebook group reaches people
    /// the leader never invited, and they see nothing of the plan until a co-leader approves.
    /// Turning it off is a deliberate choice to let the link add people directly.</para>
    /// </summary>
    public bool ApproveOffListJoins { get; set; } = true;

    /// <summary>
    /// Who runs BLUFOR Tracking on this side (#1207). The leaders choose it, per side: at TCA and AMS one
    /// player in a squad often runs it, and two factions of one promoter can differ. It drives the email
    /// each player gets after the send, and the coverage G03 shows. Default: one per squad.
    /// </summary>
    public TrackingRunners TrackingRunners { get; set; } = TrackingRunners.OnePerSquad;

    public PlanStatus Status { get; set; } = PlanStatus.Draft;

    // ── Retention (#1128): Planning deletes an ended plan 12 months after its end date ──────────
    //
    // Hex decided the 12 months on 2026-12-08. The owner gets a warning email first and can choose Keep,
    // which starts the 12 months again. See PlanRetention for the rule and the sweeper that applies it.

    /// <summary>When the owner got the "this plan will be deleted" email. Null until then, and again after Keep.</summary>
    public DateTimeOffset? RetentionWarnedAt { get; set; }

    /// <summary>When the owner last chose Keep. The 12 months then count from here, if that is later than the end date.</summary>
    public DateTimeOffset? RetentionKeptAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public ICollection<FactionStaff> Staff { get; set; } = [];
    public ICollection<Platoon> Platoons { get; set; } = [];
    public ICollection<EventPlayer> Players { get; set; } = [];
    public ICollection<InfoSection> InfoSections { get; set; } = [];
    public ICollection<MapResource> MapResources { get; set; } = [];
    public ICollection<NotificationBlast> NotificationBlasts { get; set; } = [];
    public ICollection<RadioNet> RadioNets { get; set; } = [];

    // ── The AO (MP2, #1028): Tracking's Event AO columns, same names and meanings ──────────────
    //
    // Kept on the plan exactly as Tracking keeps them on the Event, so Send to Tracking copies them
    // across unchanged. See MapFeatures.cs for why the shape is not Planning's own.

    /// <summary>The play area as a GeoJSON Polygon, as the editor authored it. Null until drawn.</summary>
    public string? AoBoundaryGeoJson { get; set; }
    public GridMode GridMode { get; set; } = GridMode.None;
    public int GridCellMeters { get; set; }
    public int? GridOriginLatE7 { get; set; }
    public int? GridOriginLonE7 { get; set; }
    public GridLabelPlacement GridLabelPlacement { get; set; } = GridLabelPlacement.Cell;
    public GridLabelSize GridLabelSize { get; set; } = GridLabelSize.Medium;
    public int GridLineWidthPx { get; set; } = 2;
    public int GridLineOpacityPct { get; set; } = 55;
    public string GridLineColor { get; set; } = "white";
    /// <summary>A leader-supplied "Event map" tile layer, as Tracking's EventBasemap JSON. Null = none.</summary>
    public string? BasemapJson { get; set; }
    public int? CenterLatE7 { get; set; }
    public int? CenterLonE7 { get; set; }

    // ── The offline pack and its tile test (MP1, #1027). Planning only: Tracking decides its own pack
    //    from these when the side is sent.

    /// <summary>Lowest zoom in the players' offline pack. 13 by default (README "Map pack").</summary>
    public int MapMinZoom { get; set; } = 13;
    /// <summary>Highest zoom: 16 for Satellite (Tracking's pack stops there), up to 18 for the leader's own event map.</summary>
    public int MapMaxZoom { get; set; } = 16;
    /// <summary>The last tile test: null until one ran.</summary>
    public bool? TileTestPassed { get; set; }
    public DateTimeOffset? TileTestAt { get; set; }
    /// <summary>What the last test found wrong, in words a leader can act on. Null when it passed.</summary>
    public string? TileTestError { get; set; }

    // ── Radio (CM2, #1032) ────────────────────────────────────────────────────────────────────

    /// <summary>Which legal channel list the side uses: <c>US</c> or <c>EU</c> (Q14).</summary>
    public string RadioRegion { get; set; } = "US";

    /// <summary>
    /// The event's own marshal net (for example <c>MURS1</c>), which the side must keep clear of.
    /// Null when the leader has not said. It is the event's channel, not the side's.
    /// </summary>
    public string? MarshalChannel { get; set; }
}
