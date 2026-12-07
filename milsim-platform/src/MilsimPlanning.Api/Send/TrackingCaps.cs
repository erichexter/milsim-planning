namespace MilsimPlanning.Api.Send;

/// <summary>One limit that a value breaks: where it is, what the limit is, and what to tell the leader.</summary>
public sealed record CapViolation(string Field, int? Limit, string Message);

/// <summary>
/// BLUFOR Tracking's limits (#1048), in ONE place. The Tracking client checks them before it sends,
/// and the send check (G01) reads the same numbers, so a leader sees a refusal on the check screen
/// and never as a failed send.
///
/// <para><b>WHY THESE ARE CHECKED HERE.</b> Several of Tracking's limits are database column widths
/// that no route checks first. A value past one reaches SaveChanges, fails with a database error
/// (22001), and the caller gets a bare 500 with nothing to act on. The worst one is the roster's unit
/// label: ONE label over 32 characters fails the WHOLE import, so nobody on the side is added
/// (FieldCoordDb.cs:100). A 500 is also what Tracking answers for a race on a game's wire id, so a
/// sender that treats every 500 alike would retry a value that can never pass.</para>
///
/// <para>The numbers are read from erichexter/airsoft-app services/FieldCoord.Api at 10db35a:
/// the column widths in FieldCoordDb.cs (event location 200, unit name 64, roster unit 32, callsign
/// 32, poi name and zone and route labels 120, order text 1000), EventNameRules (name 120),
/// CallsignRules (Latin-1, no '@'), ApiTokens (token name 100), and JoinCodes (a code takes at most
/// 300 uses). If Tracking changes one, the contract tests in this repo do not know: re-read them.</para>
/// </summary>
public static class TrackingCaps
{
    public const int EventNameMax = 120;      // EventNameRules.MaxLength (the column is 200)
    public const int LocationMax = 200;       // Event.Location column
    public const int UnitNameMax = 64;        // Unit.Name column
    public const int UnitLabelMax = 32;       // EventMember.Unit column: a roster row's whole "Platoon / Squad" label
    public const int CallsignMax = 32;        // EventMember.CallsignMaxLength
    public const int EmailMax = 320;          // EventMember.Email column
    public const int LabelMax = 120;          // Poi.Name, Zone.Label, Route.Label, Structure.Label
    public const int OrderTextMax = 1000;     // Order.Text column
    public const int PlanningSideMax = 64;    // T3 Event.PlanningSide
    public const int PlanningEventNameMax = 200;   // T3 Event.PlanningEventName
    /// <summary>T3: Tracking accepts a link only under this prefix, so a game cannot carry a phishing link.</summary>
    public const string PlanningUrlPrefix = "https://blufor.hexception.com/plan/";
    public const int ClientIdMax = 64;        // Order.ClientId column (the idempotency key)
    public const int TokenNameMax = 100;      // ApiTokens.NameMax
    public const int JoinCodeMaxUses = 300;   // JoinCodePolicy: more is clamped, silently
    public const int BriefingTitleMax = 200;  // T1, BUILD-PLAN section 4 (not built in Tracking yet)
    public const int BriefingBodyMax = 50_000;
    public const long BriefingFileMax = 25L * 1024 * 1024;
    public const long BriefingVersionMax = 150L * 1024 * 1024;

    /// <summary>Tracking refuses a start at or after this (EventStartRules): the invite expiry would overflow.</summary>
    public static readonly DateTimeOffset LatestStart = new(2100, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static readonly string[] Roles = ["Soldier", "SquadLeader", "PlatoonLeader", "FactionLeader", "Marshal"];
    public static readonly string[] UnitKinds = ["Platoon", "Squad"];
    public static readonly string[] AudienceScopes = ["Faction", "Platoon", "Squad"];
    public static readonly string[] ZoneTypes = ["OutOfPlay", "Staging", "Spawn", "NoFire", "Objective", "Custom"];

    /// <summary>
    /// A callsign as CallsignRules.Validate sees it (already trimmed there): not blank, at most 32,
    /// Latin-1 only because the map's glyph atlas stops at 255 (anything else draws as NOTHING on every
    /// other player's map), no control character, and no '@' (a callsign is on every teammate's map, and
    /// an address there is a leak).
    /// </summary>
    public static CapViolation? Callsign(string field, string? callsign)
    {
        string c = (callsign ?? "").Trim();
        if (c.Length == 0) return new(field, null, "A callsign cannot be blank.");
        if (c.Length > CallsignMax) return new(field, CallsignMax, $"A callsign can be at most {CallsignMax} characters.");
        if (c.Any(ch => ch > 'ÿ' || char.IsControl(ch))) return new(field, null, "A callsign must use plain Latin-1 characters.");
        if (c.Contains('@')) return new(field, null, "A callsign cannot contain '@'. Teammates see it on the map.");
        return null;
    }

    public static CapViolation? Required(string field, string? value, int max, string what)
    {
        string v = (value ?? "").Trim();
        if (v.Length == 0) return new(field, null, $"Give {what}.");
        return v.Length > max ? new(field, max, $"{Capital(what)} can be at most {max} characters.") : null;
    }

    /// <summary>T3: the first problem with a plan link, or null. The URL rule is Tracking's own (it answers 400 otherwise).</summary>
    public static CapViolation? PlanningLink(TrackingPlanningLink l) =>
        !l.Url.StartsWith(PlanningUrlPrefix, StringComparison.Ordinal) ? new("planningUrl", null, $"The plan link must start with {PlanningUrlPrefix}")
        : Optional("planningSide", l.Side, PlanningSideMax, "the side name in the plan link")
        ?? Optional("planningEventName", l.EventName, PlanningEventNameMax, "the event name in the plan link");

    public static CapViolation? Optional(string field, string? value, int max, string what)
    {
        string v = (value ?? "").Trim();
        return v.Length > max ? new(field, max, $"{Capital(what)} can be at most {max} characters.") : null;
    }

    public static CapViolation? OneOf(string field, string? value, string[] allowed)
    {
        bool ok = allowed.Any(a => string.Equals(a, (value ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
        return ok ? null : new(field, null, $"{field} must be one of {string.Join(", ", allowed)}.");
    }

    public static CapViolation? Start(string field, DateTimeOffset startsAt) =>
        startsAt >= LatestStart ? new(field, null, "The start date must be before the year 2100.") : null;

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}

/// <summary>A value that Tracking would refuse (or fail on) was caught before anything was sent.</summary>
public sealed class TrackingCapException(IReadOnlyList<CapViolation> violations)
    : Exception("Tracking would refuse: " + string.Join(" ", violations.Take(3).Select(v => $"{v.Field}: {v.Message}"))
                + (violations.Count > 3 ? $" (and {violations.Count - 3} more)" : ""))
{
    public IReadOnlyList<CapViolation> Violations { get; } = violations;

    /// <summary>Throws when there is anything in <paramref name="found"/>.</summary>
    public static void ThrowIf(IEnumerable<CapViolation?> found)
    {
        List<CapViolation> all = found.OfType<CapViolation>().ToList();
        if (all.Count > 0) throw new TrackingCapException(all);
    }
}
