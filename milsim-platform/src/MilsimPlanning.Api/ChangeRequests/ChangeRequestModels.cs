namespace MilsimPlanning.Api.ChangeRequests;

public sealed record SubmitChangeRequest(string? Note);
public sealed record ApproveChangeRequest(Guid PlatoonId, Guid SquadId, string? CommanderNote);
public sealed record DenyChangeRequest(string? CommanderNote);

/// <summary>Emails a decision about a change the leader talked over outside the app (old RosterChangeDecisionsController).</summary>
public sealed record QueueRosterDecisionRequest(Guid EventPlayerId, string? Decision, string? RequestedChangeSummary, string? CommanderNote);

public sealed record ChangeRequestCreated(Guid Id, string Status);
public sealed record MyChangeRequestDto(Guid Id, string Note, string Status, string? CommanderNote, DateTime CreatedAt, DateTime? ResolvedAt);
public sealed record PendingPlayerDto(Guid Id, string Name, string? Callsign, Guid? PlatoonId, Guid? SquadId);
public sealed record PendingChangeRequestDto(Guid Id, string Note, DateTime CreatedAt, PendingPlayerDto Player);
