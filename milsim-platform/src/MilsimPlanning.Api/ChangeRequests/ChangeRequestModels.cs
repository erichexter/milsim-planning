namespace MilsimPlanning.Api.ChangeRequests;

/// <param name="Kind">P08's choice: <c>squad</c>, <c>platoon</c> or <c>other</c> (the default).</param>
public sealed record SubmitChangeRequest(string? Note, string? Kind = null, Guid? TargetPlatoonId = null, Guid? TargetSquadId = null);
/// <param name="Notify">R05's "Email the player" box. On by default; off records the decision and sends nothing.</param>
public sealed record ApproveChangeRequest(Guid PlatoonId, Guid SquadId, string? CommanderNote, bool Notify = true);
public sealed record DenyChangeRequest(string? CommanderNote, bool Notify = true);

/// <summary>Emails a decision about a change the leader talked over outside the app (old RosterChangeDecisionsController).</summary>
public sealed record QueueRosterDecisionRequest(Guid EventPlayerId, string? Decision, string? RequestedChangeSummary, string? CommanderNote);

public sealed record ChangeRequestCreated(Guid Id, string Status);
public sealed record MyChangeRequestDto(Guid Id, string Note, string Status, string? CommanderNote, DateTime CreatedAt, DateTime? ResolvedAt,
    string Kind = "other", string? Target = null);
public sealed record PendingPlayerDto(Guid Id, string Name, string? Callsign, Guid? PlatoonId, Guid? SquadId);
public sealed record PendingChangeRequestDto(Guid Id, string Note, DateTime CreatedAt, PendingPlayerDto Player);

// ── R05 (#1038) ───────────────────────────────────────────────────────────────────────────────

/// <summary>The player a request is about, with where they are now ("1st Platoon · 1-1 Viper", or "not assigned").</summary>
public sealed record BoardPlayer(Guid Id, string Name, string? Callsign, string? Team, Guid? PlatoonId, Guid? SquadId, string Now);

/// <summary>
/// One request on R05. <paramref name="TeamMatesBySquad"/> counts, for each squad, the players on the
/// requester's team already in it, so the leader sees "4 of the 8 players in 1-2 are on team Bravo-6".
/// </summary>
public sealed record BoardRequest(
    Guid Id, string Status, string Kind, string Note, string? CommanderNote, DateTime CreatedAt, DateTime? ResolvedAt,
    BoardPlayer Player, Guid? TargetPlatoonId, Guid? TargetSquadId, string? Target,
    IReadOnlyDictionary<Guid, int> TeamMatesBySquad);

public sealed record BoardSquad(Guid Id, string Name, Guid PlatoonId, string PlatoonName, int Players);

/// <summary>R05 for one reader: staff decide; a platoon or squad leader sees their own unit's requests.</summary>
public sealed record ChangeRequestBoard(
    string ShortName, bool CanDecide,
    IReadOnlyList<BoardRequest> Waiting, IReadOnlyList<BoardRequest> Approved, IReadOnlyList<BoardRequest> Denied,
    IReadOnlyList<BoardSquad> Squads);
