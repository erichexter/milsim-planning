namespace MilsimPlanning.Api.Data.Entities;

/*
 * THE FIELD (path B, M3, #1087, board K00).
 *
 * A local field runs one special event a year. What does not change from one year to the next lives
 * here: the map, the rules, the waiver link and the people who run the field. Each year's event is a
 * faction plan with FactionPlan.FieldId set, so "past events" is a query and not a copy.
 *
 * THE WAIVER IS A LINK AND NOTHING ELSE (README Q22). BLUFOR records no acceptance, no signature and
 * no age. The field signs players in at its own gate. A test scans the model for any waiver column
 * other than WaiverUrl, so an acceptance cannot be added by accident.
 *
 * Field staff are separate from FactionStaff on purpose. Being on the field's staff lets a person run
 * events there. It gives no role on any plan: each event's plan has its own owner and co-leaders.
 */

/// <summary>Roles on a field. Stored as a number: do not reorder.</summary>
public enum FieldRole { Staff = 1, Owner = 2 }

public class Field
{
    public Guid Id { get; set; }
    public string Name { get; set; } = null!;
    /// <summary>Where it is, as people say it: "Bastrop, TX".</summary>
    public string? Location { get; set; }

    // ── The map, reused by every event here ───────────────────────────────────────────────────
    /// <summary>The AO as a GeoJSON Polygon, in the plan's shape (FactionPlan.AoBoundaryGeoJson).</summary>
    public string? AoBoundaryGeoJson { get; set; }
    /// <summary>The leader's own tile layer, in the plan's shape (FactionPlan.BasemapJson). Null = Satellite.</summary>
    public string? BasemapJson { get; set; }

    // ── Rules and waiver ──────────────────────────────────────────────────────────────────────
    public string? FpsLimits { get; set; }
    public string? EyeProtection { get; set; }
    /// <summary>The field's own waiver page. A link only: see the note at the top of this file.</summary>
    public string? WaiverUrl { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public ICollection<FieldStaff> Staff { get; set; } = [];
}

/// <summary>The field's people. Exactly one owner per field, enforced by a unique index.</summary>
public class FieldStaff
{
    public Guid Id { get; set; }
    public Guid FieldId { get; set; }
    public Guid AccountId { get; set; }
    public FieldRole Role { get; set; }
    public DateTimeOffset AddedAt { get; set; }

    public Field Field { get; set; } = null!;
    public Account Account { get; set; } = null!;
}
