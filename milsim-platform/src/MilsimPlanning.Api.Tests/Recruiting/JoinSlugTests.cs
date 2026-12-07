using FluentAssertions;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Recruiting;

namespace MilsimPlanning.Api.Tests.Recruiting;

public class JoinSlugTests
{
    [Theory]
    [InlineData("Task Force Raven", "OP: KESTREL RIDGE", "raven-kestrel-ridge")]
    [InlineData("Raven", "Kestrel Ridge", "raven-kestrel-ridge")]
    [InlineData("The Ghosts", "Operation Night Harvest", "ghosts-night-harvest")]
    public void It_reads_like_the_side_and_the_event(string side, string op, string expected) =>
        JoinSlug.From(side, op).Should().Be(expected, "the board shows this exact link");

    [Fact]
    public void Accents_and_punctuation_become_plain_letters()
    {
        // Pasted into a group text, so it has to survive being typed out by hand.
        JoinSlug.From("Fuerza Aérea", "OP: ÑANDÚ!").Should().Be("fuerza-aerea-nandu");
    }

    [Fact]
    public void A_name_with_nothing_usable_still_gives_a_link()
    {
        JoinSlug.From("!!!", "???").Should().Be("join", "a link that cannot be built is worse than a dull one");
    }

    [Fact]
    public void The_link_ends_in_a_random_tail_so_it_cannot_be_guessed()
    {
        // M7: side + event are public words. Two calls for the same names must differ.
        HashSet<string> none = new();
        string a = JoinSlug.NextFree("raven-kestrel-ridge", none);
        string b = JoinSlug.NextFree("raven-kestrel-ridge", none);

        a.Should().MatchRegex("^raven-kestrel-ridge-[a-z2-9]{6}$");
        a.Should().NotBe(b, "the tail is random");
        a.Should().NotBe("raven-kestrel-ridge", "the readable part alone is guessable");
    }

    [Fact]
    public void The_tail_has_no_look_alike_letters()
    {
        // The leader reads the link out loud. Draw many tails and look for 0, o, 1, l, i.
        HashSet<string> none = new();
        string all = string.Concat(Enumerable.Range(0, 200).Select(_ => JoinSlug.NextFree("x", none)[2..]));
        all.IndexOfAny(new[] { '0', 'o', '1', 'l', 'i' }).Should().Be(-1);
    }

    [Fact]
    public void A_very_long_name_is_cut_and_does_not_end_in_a_hyphen()
    {
        string slug = JoinSlug.From(new string('a', 60) + " side", new string('b', 60) + " event");
        slug.Length.Should().BeLessThanOrEqualTo(JoinSlug.MaxLength);
        JoinSlug.NextFree(slug, new HashSet<string>()).Length.Should().BeLessThanOrEqualTo(JoinSlug.MaxLength,
            "the tail is added after the cut and must still fit the column");
        slug.Should().NotEndWith("-", "a trailing hyphen in a pasted link looks like a typo");
    }
}

/// <summary>
/// When the link closes, for a plan that has real dates and a real zone (#1003).
/// </summary>
public class LinkCloseTests
{
    private static FactionPlan Plan(string? zone, DateOnly? starts) => new()
    {
        EventName = "OP: KESTREL RIDGE",
        SideName = "Task Force Raven",
        TimeZone = zone,
        StartsOn = starts,
    };

    [Fact]
    public void It_is_always_in_UTC()
    {
        /* Npgsql refuses a DateTimeOffset whose offset is not zero for a `timestamp with time zone`
         * column. Returning 23:59 with a -06:00 offset threw on save, and no test caught it because
         * every test plan had no start date, so this method returned null. */
        DateTimeOffset? close = RecruitingService.DefaultCloseFor(Plan("America/Chicago", new DateOnly(2099, 12, 12)));

        close.Should().NotBeNull();
        close!.Value.Offset.Should().Be(TimeSpan.Zero, "anything else cannot be stored");
    }

    [Fact]
    public void It_is_the_night_before_the_day_before_the_event()
    {
        // The board: an event on Dec 12 has a link that closes Thu Dec 10, 23:59.
        DateTimeOffset? close = RecruitingService.DefaultCloseFor(Plan("America/Chicago", new DateOnly(2099, 12, 12)));

        DateTimeOffset local = TimeZoneInfo.ConvertTime(
            close!.Value, TimeZoneInfo.FindSystemTimeZoneById("America/Chicago"));

        local.Date.Should().Be(new DateTime(2099, 12, 10));
        local.Hour.Should().Be(23);
        local.Minute.Should().Be(59);
    }

    [Fact]
    public void A_plan_with_no_start_date_has_no_close_date()
    {
        RecruitingService.DefaultCloseFor(Plan("America/Chicago", null)).Should().BeNull();
    }

    [Fact]
    public void An_unknown_zone_still_gives_a_date()
    {
        // A bad zone string is not a reason to refuse somebody a recruiting link.
        RecruitingService.DefaultCloseFor(Plan("Mars/Olympus_Mons", new DateOnly(2099, 12, 12)))
            .Should().NotBeNull();
    }
}
