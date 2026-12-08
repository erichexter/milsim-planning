using FluentAssertions;
using MilsimPlanning.Api.Radio;

namespace MilsimPlanning.Api.Tests.Radio;

/// <summary>The legal channel lists and the conflict checks behind CM2 (#1032). No database.</summary>
public class RadioPlannerTests
{
    private static NetChannels Net(string name, string primary, string? alternate = null) => new(Guid.NewGuid(), name, primary, alternate);

    [Fact]
    public void The_US_list_is_FRS_GMRS_and_MURS_and_the_EU_list_is_PMR446()
    {
        RadioChannels.Us.Channels.Should().HaveCount(22 + 22 + 5);
        RadioChannels.Us.Channels.Count(c => c.Service == "FRS").Should().Be(22);
        RadioChannels.Us.Channels.Count(c => c.Service == "GMRS").Should().Be(22);
        RadioChannels.Us.Channels.Count(c => c.Service == "MURS").Should().Be(5);
        RadioChannels.Eu.Channels.Should().HaveCount(16).And.OnlyContain(c => c.Service == "PMR446");
    }

    [Theory]
    [InlineData("US", "FRS1", "462.5625")]
    [InlineData("US", "FRS3", "462.6125")]
    [InlineData("US", "FRS8", "467.5625")]
    [InlineData("US", "FRS14", "467.7125")]
    [InlineData("US", "FRS15", "462.5500")]
    [InlineData("US", "FRS22", "462.7250")]
    [InlineData("US", "GMRS20", "462.6750")]
    [InlineData("US", "MURS1", "151.820")]
    [InlineData("US", "MURS5", "154.600")]
    [InlineData("EU", "PMR1", "446.00625")]
    [InlineData("EU", "PMR8", "446.09375")]
    [InlineData("EU", "PMR16", "446.19375")]
    public void Each_channel_has_its_published_frequency(string region, string id, string mhz) =>
        RadioChannels.Find(RadioChannels.Region(region)!, id)!.FrequencyMHz.Should().Be(decimal.Parse(mhz, System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public void GMRS_needs_a_license_and_FRS_8_to_14_are_low_power()
    {
        RadioChannels.Us.Channels.Where(c => c.Service == "GMRS").Should().OnlyContain(c => c.NeedsLicense);
        RadioChannels.Us.Channels.Where(c => c.Service != "GMRS").Should().OnlyContain(c => !c.NeedsLicense);
        RadioChannels.Us.Channels.Where(c => c.Service == "FRS" && c.LowPower).Select(c => c.Number).Should().Equal(8, 9, 10, 11, 12, 13, 14);
    }

    [Fact]
    public void A_channel_from_another_region_is_not_found()
    {
        RadioChannels.Find(RadioChannels.Us, "PMR1").Should().BeNull();
        RadioChannels.Find(RadioChannels.Eu, "FRS1").Should().BeNull();
        RadioChannels.Find(RadioChannels.Us, "FRS23").Should().BeNull();
        RadioChannels.Region("JP").Should().BeNull();
    }

    [Fact]
    public void Two_nets_on_one_channel_conflict_and_the_rest_do_not()
    {
        var nets = new[] { Net("Hammer", "FRS1", "FRS2"), Net("Anvil", "FRS3", "FRS4"), Net("Spear", "FRS3", "FRS6"), Net("Viper", "FRS8") };
        IReadOnlyList<RadioConflict> conflicts = RadioPlanner.Conflicts(RadioChannels.Us, null, nets);

        conflicts.Should().ContainSingle();
        conflicts[0].ChannelLabel.Should().Be("FRS 3");
        conflicts[0].Nets.Should().BeEquivalentTo("Anvil", "Spear");
        RadioPlanner.Check(RadioChannels.Us, nets[1], conflicts).Should().Be(RadioPlanner.Conflict);
        RadioPlanner.Check(RadioChannels.Us, nets[0], conflicts).Should().Be(RadioPlanner.Ok);
        RadioPlanner.Check(RadioChannels.Us, nets[3], conflicts).Should().Be(RadioPlanner.Ok);
    }

    [Fact]
    public void Two_nets_with_one_name_on_one_channel_are_a_conflict_and_both_are_marked()
    {
        // #1251 (M6): both "Command", both FRS 1. Folding by name made them one net and showed no conflict.
        var nets = new[] { Net("Command", "FRS1"), Net("Command", "FRS1"), Net("Anvil", "FRS3") };
        IReadOnlyList<RadioConflict> conflicts = RadioPlanner.Conflicts(RadioChannels.Us, null, nets);

        conflicts.Should().ContainSingle().Which.NetIds.Should().BeEquivalentTo(new[] { nets[0].Id, nets[1].Id });
        RadioPlanner.Check(RadioChannels.Us, nets[0], conflicts).Should().Be(RadioPlanner.Conflict);
        RadioPlanner.Check(RadioChannels.Us, nets[1], conflicts).Should().Be(RadioPlanner.Conflict);
        RadioPlanner.Check(RadioChannels.Us, nets[2], conflicts).Should().Be(RadioPlanner.Ok);   // control: a clean net stays ok
    }

    [Fact]
    public void One_net_with_one_channel_as_primary_and_alternate_is_not_a_conflict_with_itself()
    {
        var nets = new[] { Net("Command", "FRS1", "FRS1") };
        RadioPlanner.Conflicts(RadioChannels.Us, null, nets).Should().BeEmpty();
    }

    [Fact]
    public void A_conflict_is_by_frequency_so_FRS_3_and_GMRS_3_clash()
    {
        var nets = new[] { Net("Anvil", "FRS3"), Net("Command", "GMRS3") };
        IReadOnlyList<RadioConflict> conflicts = RadioPlanner.Conflicts(RadioChannels.Us, null, nets);
        conflicts.Should().ContainSingle().Which.FrequencyMHz.Should().Be(462.6125m);
        conflicts[0].ChannelLabel.Should().Be("FRS 3 / GMRS 3");
    }

    [Fact]
    public void An_alternate_on_another_nets_primary_is_a_conflict_too()
    {
        var nets = new[] { Net("Hammer", "FRS1", "FRS7"), Net("Viper", "FRS7") };
        RadioPlanner.Conflicts(RadioChannels.Us, null, nets).Should().ContainSingle().Which.Nets.Should().BeEquivalentTo("Hammer", "Viper");
    }

    [Fact]
    public void A_net_on_the_marshal_net_conflicts_and_says_so()
    {
        var nets = new[] { Net("Hammer", "MURS1"), Net("Anvil", "FRS3") };
        IReadOnlyList<RadioConflict> conflicts = RadioPlanner.Conflicts(RadioChannels.Us, "MURS1", nets);
        conflicts.Should().ContainSingle().Which.Marshal.Should().BeTrue();
        RadioPlanner.Check(RadioChannels.Us, nets[0], conflicts).Should().Be(RadioPlanner.Conflict);
        RadioPlanner.Check(RadioChannels.Us, nets[1], conflicts).Should().Be(RadioPlanner.Ok);
    }

    [Fact]
    public void GMRS_without_a_conflict_is_marked_license_and_a_foreign_channel_is_not_in_region()
    {
        var nets = new[] { Net("Command", "GMRS20", "GMRS18"), Net("Old", "PMR3") };
        IReadOnlyList<RadioConflict> conflicts = RadioPlanner.Conflicts(RadioChannels.Us, null, nets);
        RadioPlanner.Check(RadioChannels.Us, nets[0], conflicts).Should().Be(RadioPlanner.License);
        RadioPlanner.Check(RadioChannels.Us, nets[1], conflicts).Should().Be(RadioPlanner.NotInRegion);
    }

    [Fact]
    public void The_CHIRP_CSV_has_CHIRPs_columns_and_one_memory_per_channel()
    {
        string csv = RadioPlanner.ChirpCsv(RadioChannels.Us,
            [Net("Hammer", "FRS1", "FRS2"), Net("=Spear, 5th", "FRS8"), Net("Command", "GMRS20")]);
        string[] lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        lines[0].Should().Be(RadioPlanner.ChirpHeader);
        lines.Should().HaveCount(1 + 4);
        int columns = RadioPlanner.ChirpHeader.Split(',').Length;
        lines.Skip(1).Should().OnlyContain(l => l.Split(',').Length == columns, "a typed comma must not add a column");

        lines[1].Should().StartWith("1,HAMMER,462.562500,,0.000000,,88.5,88.5,023,NN,023,Tone->Tone,NFM,12.50,,2.0W,");
        lines[2].Should().StartWith("2,HAMMER-A,462.587500,");
        lines[3].Split(',')[1].Should().Be("SPEAR  5", "the formula sign is dropped, the comma blanked, and the name cut to 8");
        lines[3].Split(',')[15].Should().Be("0.5W", "FRS 8 is a low-power channel");
        lines[4].Split(',')[12].Should().Be("FM", "GMRS 20 is a wide channel");
        csv.Should().NotContain("=Spear");
    }
}
