namespace MilsimPlanning.Api.Email;

/// <summary>A roster row waiting for the person whose email it names to accept or decline it.</summary>
public sealed record PendingInvitation(
    Guid EventPlayerId,
    Guid PlanId,
    string EventName,
    string SideName,
    string PlayerName,
    string? InvitedBy,
    DateOnly? StartsOn);
