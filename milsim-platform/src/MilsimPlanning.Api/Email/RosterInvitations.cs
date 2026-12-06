namespace MilsimPlanning.Api.Email;

/// <summary>A roster row waiting for the person whose email it names to accept or decline it.</summary>
public sealed record PendingInvitation(
    Guid EventPlayerId,
    Guid PlanId,
    string EventName,
    string SideName,
    string PlayerName,
    /// <summary>
    /// The leader's display name, or "a leader". NEVER their email address: this is shown to somebody
    /// who has not agreed to anything yet, often because that leader pasted their address into a roster,
    /// so handing back the leader's address in return is a leak in both directions.
    /// </summary>
    string InvitedBy,
    /// <summary>So the person can turn down everything from one sender in a single action.</summary>
    Guid? InvitedByAccountId,
    DateOnly? StartsOn);

/// <summary>
/// The invitation list. <paramref name="Total"/> is how many are pending in all, which can exceed the
/// number returned: a single sender is limited in how many can crowd the list at once, so that one
/// person creating plans cannot bury a real invitation.
/// </summary>
public sealed record PendingInvitations(
    IReadOnlyList<PendingInvitation> Items,
    int Total,
    int Shown);
