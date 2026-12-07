namespace MilsimPlanning.Api.Data.Entities;

/*
 * THE SIDE'S MAP (MP2, #1028), shaped like BLUFOR Tracking's on purpose.
 *
 * Tracking's editor (airsoft-app services/FieldCoord.Api, Domain.cs and Gameplan.cs at 10db35a) saves
 * an event's AO on the Event row and its features in Route, RoutePoint, Zone, Structure, StreetLabel
 * and Poi. Planning keeps the same columns, the same enum names and numbers, and the same E7
 * coordinates, with FactionPlanId where Tracking has EventId. Two things follow: the vendored editor
 * talks to Planning through a thin adapter with no translation, and Send to Tracking (G01) copies rows
 * across rather than converting them. A column renamed "for clarity" here would be a conversion bug
 * waiting there.
 *
 * The class names carry a Map prefix only because "Route" collides with ASP.NET's [Route] attribute
 * in every controller file.
 *
 * WHAT PLANNING ADDS. Points and zones have an audience (MP2: everyone, a platoon, a squad, or
 * "Leaders" which stays in Planning). Tracking addresses a unit by its wire id, which does not exist
 * until the side is sent, so Planning stores its own unit id beside the scope; Send maps it. And a
 * leaders-only feature is flagged so Send never takes it.
 */

/// <summary>Tracking's GridMode, same names and numbers.</summary>
public enum GridMode { None = 0, Simple = 1, Military = 2 }

/// <summary>Tracking's GridLabelPlacement.</summary>
public enum GridLabelPlacement { Cell = 0, Corner = 1, Edge = 2 }

/// <summary>Tracking's GridLabelSize.</summary>
public enum GridLabelSize { Small = 0, Medium = 1, Large = 2 }

/// <summary>Tracking's ZoneType.</summary>
public enum ZoneType { OutOfPlay = 0, Staging = 1, Spawn = 2, NoFire = 3, Objective = 4, Custom = 5 }

/// <summary>Tracking's MapSource: where a structure or street came from.</summary>
public enum MapSource { Osm = 0, Manual = 1 }

/// <summary>Tracking's IconType for a point.</summary>
public enum IconType
{
    Unspecified = 0, Attack = 1, Defend = 2, Rally = 3, Hazard = 4, Recon = 5, Objective = 6, Custom = 7,
    Fob = 8, Cover = 9, Cache = 10, Vehicle = 11, Contact = 12, Medic = 13,
}

/// <summary>Tracking's Affiliation (the marker's ring color).</summary>
public enum Affiliation { Unknown = 0, Friendly = 1, Enemy = 2, Neutral = 3 }

/// <summary>Tracking's AudienceScope: the whole side, one platoon, or one squad.</summary>
public enum AudienceScope { Faction = 1, Platoon = 2, Squad = 3 }

/// <summary>A movement route (axis of advance): Tracking's Route.</summary>
public class MapRoute
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactionPlanId { get; set; }
    /// <summary>Per plan, from 1. The editor addresses routes by this, as Tracking's does.</summary>
    public uint WireId { get; set; }
    public string Label { get; set; } = "";
    /// <summary>0x00RRGGBB.</summary>
    public int Color { get; set; }
    /// <summary>Always 0 in Planning: there are no members with wire ids before the send.</summary>
    public uint AuthorWireId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public List<MapRoutePoint> Points { get; set; } = [];
}

public class MapRoutePoint
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RouteId { get; set; }
    public int Ordinal { get; set; }
    public int LatE7 { get; set; }
    public int LonE7 { get; set; }
}

/// <summary>A typed polygon on the map: Tracking's Zone, plus Planning's audience.</summary>
public class MapZone
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactionPlanId { get; set; }
    public ZoneType Type { get; set; }
    public string PolygonJson { get; set; } = "";
    public int FillColorRgb { get; set; }
    public int FillOpacityPct { get; set; }
    public string? Label { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    // Planning only (see the note at the top of this file).
    public AudienceScope AudienceScope { get; set; } = AudienceScope.Faction;
    public Guid? AudienceUnitId { get; set; }
    public bool LeadersOnly { get; set; }
}

/// <summary>A numbered building: Tracking's Structure.</summary>
public class MapStructure
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactionPlanId { get; set; }
    public int Number { get; set; }
    public int LatE7 { get; set; }
    public int LonE7 { get; set; }
    public string? FootprintJson { get; set; }
    public string? Label { get; set; }
    public MapSource Source { get; set; } = MapSource.Manual;
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A named road: Tracking's StreetLabel.</summary>
public class MapStreetLabel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactionPlanId { get; set; }
    public string GeometryJson { get; set; } = "";
    public string Name { get; set; } = "";
    public MapSource Source { get; set; } = MapSource.Manual;
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A point on the map: Tracking's Poi, plus Planning's unit id and leaders-only flag.</summary>
public class MapPoi
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FactionPlanId { get; set; }
    public uint WireId { get; set; }
    public IconType Icon { get; set; }
    public int Color { get; set; }
    public Affiliation Affiliation { get; set; } = Affiliation.Unknown;
    public string? Name { get; set; }
    public int LatE7 { get; set; }
    public int LonE7 { get; set; }
    /// <summary>0 = a point.</summary>
    public int RadiusM { get; set; }
    public AudienceScope AudienceScope { get; set; } = AudienceScope.Faction;
    /// <summary>Tracking's column; null until the side is sent and its units have wire ids.</summary>
    public uint? AudienceUnitWireId { get; set; }
    public bool IsObjective { get; set; }
    /// <summary>Game-relative expiry; 0 = none. Planning never sets one.</summary>
    public long ExpireT { get; set; }
    public bool Retracted { get; set; }
    public uint AuthorWireId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    // Planning only.
    public Guid? AudienceUnitId { get; set; }
    /// <summary>"Leaders (Planning only, not sent)": shown to the side's leaders in Planning, never sent to Tracking.</summary>
    public bool LeadersOnly { get; set; }
}
