namespace MilsimPlanning.Api.Data.Entities;

/// <summary>
/// One radio net on a side (CM2, #1032): a name, the unit that talks on it, and a primary and an
/// alternate channel from the plan's region list (<see cref="Radio.RadioChannels"/>).
///
/// <para>The unit is the side as a whole (both ids null), one platoon, or one squad. It decides who
/// sees the net: players see their own unit's nets and the side-wide ones; leaders see them all.</para>
///
/// <para>Channels are stored by id (<c>FRS3</c>), never by frequency typed in. The id is checked
/// against the region list on every write, so only a legal channel can be saved.</para>
/// </summary>
public class RadioNet
{
    public Guid Id { get; set; }
    public Guid FactionPlanId { get; set; }

    /// <summary>The call name players hear, for example "Hammer". At most 32 characters.</summary>
    public string Name { get; set; } = null!;

    public Guid? PlatoonId { get; set; }
    public Guid? SquadId { get; set; }

    public string PrimaryChannel { get; set; } = null!;
    public string? AlternateChannel { get; set; }

    public int Order { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public FactionPlan FactionPlan { get; set; } = null!;
}
