namespace MilsimPlanning.Api.Data.Entities;

/// <summary>Where a faction plan is in its life (README section 2 "Words").</summary>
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
    public string? FieldName { get; set; }
    public string? EventSiteUrl { get; set; }
    public string? Description { get; set; }

    // The side (C02)
    public string SideName { get; set; } = null!;
    public string? ShortName { get; set; }
    /// <summary>Side color as #RRGGBB. BLUFOR teal by default (DS1).</summary>
    public string SideColor { get; set; } = "#2EC4B6";
    /// <summary>The opponent is only a name in path A.</summary>
    public string OpforName { get; set; } = "OPFOR";
    public int? Cap { get; set; }

    public PlanStatus Status { get; set; } = PlanStatus.Draft;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public ICollection<FactionStaff> Staff { get; set; } = [];
    public ICollection<Platoon> Platoons { get; set; } = [];
    public ICollection<EventPlayer> Players { get; set; } = [];
    public ICollection<InfoSection> InfoSections { get; set; } = [];
    public ICollection<MapResource> MapResources { get; set; } = [];
    public ICollection<NotificationBlast> NotificationBlasts { get; set; } = [];
}
