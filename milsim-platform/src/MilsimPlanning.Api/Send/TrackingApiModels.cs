using System.Text.Json;
using System.Text.Json.Serialization;

namespace MilsimPlanning.Api.Send;

// ── Requests: what Planning sends. Names and shapes are Tracking's (airsoft-app 10db35a). ─────────

public sealed record CreateTrackingEvent(string Name, string? Location, DateTimeOffset StartsAt, int SessionCount = 1,
    int? CenterLatE7 = null, int? CenterLonE7 = null, string? Callsign = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? EndsAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TimeZone = null,
    TrackingPlanningLink? Link = null)
{
    // Flat on the wire (T3): four optional fields. Absent, not null, when there is no link, so a Tracking
    // without events.planningLink sees the same body as before. EndsAt and TimeZone (T2) are left out the same way.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Guid? PlanningEventId => Link?.EventId;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PlanningUrl => Link?.Url;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PlanningSide => Link?.Side;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PlanningEventName => Link?.EventName;
    [JsonIgnore] public TrackingPlanningLink? Link { get; init; } = Link;
}

/// <summary>T3: where a game was planned. <c>Url</c> must start with <see cref="TrackingCaps.PlanningUrlPrefix"/>; Tracking refuses any other.</summary>
public sealed record TrackingPlanningLink(Guid EventId, string Url, string Side, string EventName);

/// <summary>
/// Every field optional: Tracking's edit is a patch (absent = unchanged). <c>EndsAt</c> and <c>TimeZone</c> (T2) are
/// left out of the body when null, not written as null, so a Tracking that does not know them never sees the names.
/// </summary>
public sealed record EditTrackingEvent(string? Name = null, string? Location = null, DateTimeOffset? StartsAt = null, int? SessionCount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? EndsAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TimeZone = null,
    TrackingPlanningLink? Link = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Guid? PlanningEventId => Link?.EventId;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PlanningUrl => Link?.Url;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PlanningSide => Link?.Side;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PlanningEventName => Link?.EventName;
    [JsonIgnore] public TrackingPlanningLink? Link { get; init; } = Link;
}

public sealed record TrackingRosterRow(string Email, string Callsign, string? Unit, string Role, int? PlatoonColor = null);

public sealed record TrackingGrid(string Mode, int CellMeters, int? OriginLatE7 = null, int? OriginLonE7 = null,
    string? LabelPlacement = null, string? LabelSize = null, int? LineWidthPx = null, int? LineOpacityPct = null, string? LineColor = null);

public sealed record TrackingBasemap(string? Name, string TileUrl, string? Attribution, int? MinZoom, int? MaxZoom, bool Attested);

public sealed record CreateTrackingPoi(string Icon, int Color, int LatE7, int LonE7, int RadiusM, string AudienceScope,
    uint? AudienceUnitWireId, bool Objective, long ExpireT, uint AuthorWireId, string? Name = null, string? Affiliation = null);

public sealed record CreateTrackingZone(string Type, JsonElement Polygon, int? FillColorRgb = null, int? FillOpacityPct = null, string? Label = null);

public sealed record CreateTrackingOrder(string Text, string AudienceScope, uint? AudienceUnitWireId, uint AuthorWireId,
    uint? PoiWireId = null, long ExpireT = 0, string? ClientId = null);

public sealed record BriefingSection(string Title, string BodyMarkdown, string Audience = "all");

/// <summary>A join code for walk-ups: <c>Kind</c> "invite" lives until the game ends; <c>MaxUses</c> 1 to 300.</summary>
public sealed record CreateTrackingJoinCode(string Kind = "invite", int? MaxUses = null, string? Role = null, Guid? UnitId = null);

// ── Answers ───────────────────────────────────────────────────────────────────────────────────────

public sealed record TrackingSession(int Index, int Count, bool ClockRunning);
public sealed record TrackingCenter(int LatE7, int LonE7);

/// <summary>POST /events: the summary plus the creator's own row (the sender is the owner and FactionLeader).</summary>
public sealed record TrackingEventCreated(Guid Id, uint WireId, string Name, string? Location, DateTimeOffset StartsAt, string State,
    TrackingSession Session, int MemberCount, uint MyWireId, string MyCallsign, TrackingCenter? Center);

public sealed record TrackingEventSummary(Guid Id, uint WireId, string Name, string? Location, DateTimeOffset StartsAt, string State,
    TrackingSession Session, int MemberCount);

/// <summary>GET /events/mine: a game the caller is on, with their own row (<c>OwnerIsMe</c> is the owner check, Q23).</summary>
public sealed record TrackingMine(Guid Id, uint WireId, string Name, string? Location, DateTimeOffset StartsAt, string State,
    TrackingSession Session, uint MyWireId, string Role, bool Revoked, DateTimeOffset? RevokedAt, string MyCallsign,
    int MemberCount, int OnMapCount, bool PhoneSetUp, TrackingCenter? Center, bool HasBoundary, string? LeaderCallsign, bool OwnerIsMe);

public sealed record TrackingMember(uint WireId, string? Email, bool EmailHidden, string Callsign, string? Unit, string Kind,
    uint? UnitWireId, string Role, int? PlatoonColor, bool Keyed, bool Revoked, bool CanSign, bool SignedUp, bool CheckedIn,
    DateTimeOffset? KeyIssuedAt, DateTimeOffset? InvitedAt,
    DateTimeOffset? GateScannedAt = null);

/// <summary><c>EndsAt</c> and <c>TimeZone</c> are T2 (airsoft-app Program.cs:838-839): null when never sent, or on an older Tracking.</summary>
public sealed record TrackingEventDetail(Guid Id, uint WireId, string Name, string? Location, DateTimeOffset StartsAt, string State,
    TrackingSession Session, IReadOnlyList<TrackingMember> Members, JsonElement? Boundary, TrackingGridAnswer Grid, TrackingBasemapAnswer? Basemap,
    DateTimeOffset? EndsAt = null, string? TimeZone = null);

public sealed record TrackingUnit(uint WireId, string Name, string Kind, uint? ParentUnitWireId);

public sealed record RosterImportError(string? Email, string? Callsign, string Issue);
public sealed record TrackingRosterResult(int Added, int Updated, IReadOnlyList<RosterImportError> Errors, int Total, int UnitsCreated);

public sealed record TrackingGridAnswer(string Mode, int CellMeters, int? OriginLatE7, int? OriginLonE7, string LabelPlacement,
    string LabelSize, int LineWidthPx, int LineOpacityPct, string LineColor);
public sealed record TrackingBasemapAnswer(string Name, string TileUrl, string Attribution, int MinZoom, int MaxZoom, DateTimeOffset? AttestedAt);
public sealed record TrackingAoConfig(JsonElement? Boundary, TrackingGridAnswer Grid, TrackingBasemapAnswer? Basemap);

public sealed record TrackingAudience(string Scope, uint? UnitWireId);
public sealed record TrackingPoi(uint WireId, string Icon, int Color, string? Name, string Affiliation, int LatE7, int LonE7, int RadiusM,
    TrackingAudience Audience, bool Objective, long ExpireT, bool Retracted, uint AuthorWireId, DateTimeOffset CreatedAt);
public sealed record TrackingPoiList(uint AsMember, IReadOnlyList<TrackingPoi> Pois);

public sealed record TrackingZone(Guid Id, string Type, JsonElement Polygon, int FillColorRgb, int FillOpacityPct, string? Label, DateTimeOffset CreatedAt);
public sealed record TrackingZoneList(IReadOnlyList<TrackingZone> Zones);

public sealed record TrackingOrder(uint WireId, uint? PoiWireId, string Text, TrackingAudience Audience, long ExpireT, bool Retracted,
    uint AuthorWireId, DateTimeOffset CreatedAt, string? MyAck);

/// <summary>
/// The plaintext <c>Code</c> is in this answer ONCE. Tracking stores only its hash and cannot show it
/// again, so whoever calls <c>CreateJoinCodeAsync</c> must keep it.
/// </summary>
public sealed record TrackingJoinCode(Guid Id, string Code, string JoinUrl, DateTimeOffset ExpiresAt, int MaxUses, string Role, Guid? UnitId, string Kind);

/// <summary>
/// A live code as Tracking lists it (<c>GET /events/{id}/join-codes</c>, #1056). <c>Hint</c> is the last
/// characters only: Tracking never lists the code itself. <c>Uses</c> counts people who joined with it.
/// </summary>
public sealed record TrackingJoinCodeInfo(Guid Id, string? Hint, string Role, DateTimeOffset ExpiresAt, int MaxUses, int Uses,
    DateTimeOffset? RevokedAt, bool Usable, string Kind);

/// <summary>One of the sender's personal API tokens, as Tracking lists them (<c>GET /auth/tokens</c>). No secret.</summary>
public sealed record TrackingApiTokenInfo(Guid Id, string Name, string Scope, string Hint, DateTimeOffset CreatedAt,
    DateTimeOffset? LastUsedAt, DateTimeOffset? RevokedAt);

/// <summary>
/// A token Tracking just made. <c>Token</c> is the secret, in this answer once. It is a
/// <see cref="TrackingToken"/>, so printing this record shows "[Tracking token]", not the value.
/// </summary>
public sealed record TrackingApiTokenMade(Guid Id, string Name, string Scope, string Hint, DateTimeOffset CreatedAt, TrackingToken Token);

public sealed record TrackingRevoked(uint WireId, DateTimeOffset RevokedAt, string? Reason);

/// <summary>T1, the Event briefing: a new immutable version. NOT BUILT IN TRACKING YET (see <see cref="TrackingFeatures.Briefing"/>).</summary>
public sealed record TrackingBriefingVersion(int Version, DateTimeOffset PublishedAt);
public sealed record TrackingBriefingFile(Guid Id, string Name, string ContentType, long SizeBytes, string Sha256);

/// <summary>The /meta feature names Planning reads.</summary>
public static class TrackingFeatures
{
    public const string Me = "me";
    public const string JoinCodeKinds = "joinCodes.kind";
    public const string EventsMineDetails = "events.mine.details";
    public const string CreateEventPinCallsign = "events.create.pinCallsign";
    public const string EventNameRules = "events.nameRules";

    /// <summary>T1 (BUILD-PLAN section 4). Tracking master does not have it, so every briefing call asks /meta first.</summary>
    public const string Briefing = "events.briefing";

    /// <summary>T3 (BUILD-PLAN section 4): the four <c>planning*</c> fields on a game. Until /meta lists it, the send leaves the link out.</summary>
    public const string PlanningLink = "events.planningLink";

    /// <summary>T5 (BUILD-PLAN section 4): <c>PUT /events/{id}/units/{wire}</c>. Until /meta lists it, G06 greys out a unit rename.</summary>
    public const string UnitsRename = "units.rename";

    /// <summary>T2 (BUILD-PLAN section 4): <c>EndsAt</c> and <c>TimeZone</c> on create and edit. Without it Planning keeps the end time to itself.</summary>
    public const string EndsAtTimeZone = "events.endsAtTimeZone";

    /// <summary>
    /// T11 (BUILD-PLAN section 4, optional): <c>PUT /events/{id}/members/{wire}/role</c>, which changes ONLY the role.
    /// Without it a role change goes by roster import with the unit and callsign Tracking has now, so it still works.
    /// </summary>
    public const string MembersRole = "members.role";

    /// <summary>
    /// T4 (BUILD-PLAN section 4, airsoft-app #60): a marshal marks a player at the gate, and each member carries
    /// <c>gateScannedAt</c>. A Tracking without it has no such field, so G05 shows no gate data at all.
    /// </summary>
    public const string MembersGateScan = "members.gateScan";
}
