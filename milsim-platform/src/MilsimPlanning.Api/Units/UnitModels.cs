namespace MilsimPlanning.Api.Units;

public sealed record CreatePlatoonRequest(string? Name, bool IsCommandElement = false);
public sealed record CreateSquadRequest(string? Name);

/// <summary>Rename a platoon or a squad (H01).</summary>
public sealed record RenameUnitRequest(string? Name);

/// <summary>
/// One squad in a declarative <c>set_units</c> call (#1022). <see cref="Id"/> names an existing squad to
/// keep and rename; null makes a new one. A squad left out of the list is deleted.
/// </summary>
public sealed record SetUnitsSquad(Guid? Id, string? Name, Guid? LeaderPlayerId = null);

/// <summary>
/// One platoon in a declarative <c>set_units</c> call (#1022). <see cref="Id"/> names an existing platoon
/// to keep; null makes a new one. A platoon left out of the list is deleted, with its squads.
/// </summary>
public sealed record SetUnitsPlatoon(Guid? Id, string? Name, bool IsCommandElement, List<SetUnitsSquad>? Squads, Guid? LeaderPlayerId = null);

/// <summary>
/// BLUFOR Tracking's caps on a unit, checked here so a side never fails the send with a 500 later
/// (ADVERSARIAL-REVIEW-2 item 19). A unit label over 32 characters fails the whole Tracking import, so
/// each platoon and squad name is held to 32. Tracking's separate 64-character unit name is looser and
/// is met by anything that fits 32.
/// </summary>
public static class UnitLimits
{
    public const int MaxName = 32;
}

/// <summary>Null unassigns.</summary>
public sealed record AssignSquadRequest(Guid? SquadId);

/// <summary>Null unassigns. A platoon assignment is the platoon's HQ slot: it clears the squad.</summary>
public sealed record SetPlayerPlatoonRequest(Guid? PlatoonId);

/// <summary>A free-text position label such as "XO" or "Medic". Null or blank clears it.</summary>
public sealed record SetPlayerRoleRequest(string? Role);

/// <summary>
/// "player", "squadLeader" or "platoonLeader" (#1247). This is the real unit role that gives a person a
/// leader's rights. It is not the free-text label in <see cref="SetPlayerRoleRequest"/>.
/// </summary>
public sealed record SetPlayerUnitRoleRequest(string? UnitRole);

/// <summary>Moves several players to one place. <see cref="Destination"/> is <c>squad:{id}</c> or <c>platoon:{id}</c>.</summary>
public sealed record BulkAssignRequest(List<Guid>? PlayerIds, string? Destination);

public sealed record PlatoonCreated(Guid Id, string Name, bool IsCommandElement);
public sealed record SquadCreated(Guid Id, Guid PlatoonId, string Name);

/// <summary>What anyone on the side sees of a player. No email: players do not get each other's addresses.</summary>
public sealed record PlayerDto(Guid Id, string Name, string? Callsign, string? TeamAffiliation, string? Role, string UnitRole = "Player");
public sealed record SquadDto(Guid Id, string Name, List<PlayerDto> Players);
public sealed record PlatoonDto(Guid Id, string Name, bool IsCommandElement, List<PlayerDto> HqPlayers, List<SquadDto> Squads);
public sealed record RosterHierarchyDto(List<PlatoonDto> Platoons, List<PlayerDto> UnassignedPlayers);

public sealed record UnitRef(Guid Id, string Name);

/// <summary>The caller's own place on the side (old PlayerController "my assignment").</summary>
public sealed record MyAssignmentDto(
    Guid Id,
    string Name,
    string? Callsign,
    string? TeamAffiliation,
    string? Role,
    UnitRef? Platoon,
    UnitRef? Squad,
    bool IsAssigned);
