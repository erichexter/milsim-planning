namespace MilsimPlanning.Api.Units;

public sealed record CreatePlatoonRequest(string? Name, bool IsCommandElement = false);
public sealed record CreateSquadRequest(string? Name);

/// <summary>Null unassigns.</summary>
public sealed record AssignSquadRequest(Guid? SquadId);

/// <summary>Null unassigns. A platoon assignment is the platoon's HQ slot: it clears the squad.</summary>
public sealed record SetPlayerPlatoonRequest(Guid? PlatoonId);

/// <summary>A free-text position label such as "XO" or "Medic". Null or blank clears it.</summary>
public sealed record SetPlayerRoleRequest(string? Role);

/// <summary>Moves several players to one place. <see cref="Destination"/> is <c>squad:{id}</c> or <c>platoon:{id}</c>.</summary>
public sealed record BulkAssignRequest(List<Guid>? PlayerIds, string? Destination);

public sealed record PlatoonCreated(Guid Id, string Name, bool IsCommandElement);
public sealed record SquadCreated(Guid Id, Guid PlatoonId, string Name);

/// <summary>What anyone on the side sees of a player. No email: players do not get each other's addresses.</summary>
public sealed record PlayerDto(Guid Id, string Name, string? Callsign, string? TeamAffiliation, string? Role);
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
