using FluentAssertions;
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
    public void The_second_side_of_one_event_gets_a_number()
    {
        HashSet<string> taken = new(StringComparer.OrdinalIgnoreCase) { "raven-kestrel-ridge" };
        JoinSlug.NextFree("raven-kestrel-ridge", taken).Should().Be("raven-kestrel-ridge-2");

        taken.Add("raven-kestrel-ridge-2");
        JoinSlug.NextFree("raven-kestrel-ridge", taken).Should().Be("raven-kestrel-ridge-3",
            "a number, not a random suffix: the leader reads this out loud");
    }

    [Fact]
    public void A_free_slug_is_left_alone()
    {
        JoinSlug.NextFree("raven-kestrel-ridge", new HashSet<string>()).Should().Be("raven-kestrel-ridge");
    }

    [Fact]
    public void A_very_long_name_is_cut_and_does_not_end_in_a_hyphen()
    {
        string slug = JoinSlug.From(new string('a', 60) + " side", new string('b', 60) + " event");
        slug.Length.Should().BeLessThanOrEqualTo(JoinSlug.MaxLength);
        slug.Should().NotEndWith("-", "a trailing hyphen in a pasted link looks like a typo");
    }
}
