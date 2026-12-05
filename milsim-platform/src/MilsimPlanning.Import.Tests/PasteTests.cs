using FluentAssertions;

namespace MilsimPlanning.Import.Tests;

/// <summary>
/// The C03c acceptance test: a Facebook "Going" paste of 222 lines gives 64 clean names as places to claim,
/// and nobody is emailed. Plus the other pastes a leader may arrive with.
/// </summary>
public class PasteTests
{
    [Fact]
    public void A_facebook_going_paste_of_222_lines_gives_64_names()
    {
        var text = Fixtures.Text("facebook-going.txt");
        text.Split('\n').Count(l => l.Length > 0).Should().Be(222, "the fixture is the stated size");

        var preview = ImportEngine.ParseText(text, "paste", new ImportOptions());

        preview.IsFatal.Should().BeFalse();
        preview.SourceKind.Should().Be(ImportSourceKind.PastedNames);
        preview.Players.Should().HaveCount(64);
    }

    [Fact]
    public void Every_name_from_that_paste_is_a_place_to_claim()
    {
        var preview = ImportEngine.ParseText(Fixtures.Text("facebook-going.txt"), "paste", new ImportOptions());

        preview.Players.Should().AllSatisfy(p => p.IsPlaceToClaim.Should().BeTrue());
        preview.Summary.PlacesToClaim.Should().Be(64);
        preview.Summary.WithEmail.Should().Be(0);
    }

    [Fact]
    public void The_chrome_never_becomes_a_player()
    {
        var preview = ImportEngine.ParseText(Fixtures.Text("facebook-going.txt"), "paste", new ImportOptions());

        var names = preview.Players.Select(p => p.Name!).ToList();

        names.Should().NotContain("Going");
        names.Should().NotContain("Message");
        names.Should().NotContain("Add friend");
        names.Should().NotContain("Friends");
        names.Should().NotContain("Search");
        names.Should().NotContain("See more");
        names.Should().NotContain("64 Going");
        names.Should().NotContain(n => n.Contains("mutual"));
    }

    [Fact]
    public void Names_are_kept_whole_and_distinct()
    {
        var preview = ImportEngine.ParseText(Fixtures.Text("facebook-going.txt"), "paste", new ImportOptions());

        preview.Players.Select(p => p.Name).Should().OnlyHaveUniqueItems();
        preview.Players.Should().AllSatisfy(p => p.Name.Should().MatchRegex(@"^\S+( \S+)+$"));
    }

    [Fact]
    public void A_one_name_per_line_paste_works_with_no_chrome_at_all()
    {
        const string text = "Ava Brennan\nCole Marsh\nMara Okafor\n";

        var preview = ImportEngine.ParseText(text, "paste", new ImportOptions());

        preview.Players.Select(p => p.Name).Should().Equal("Ava Brennan", "Cole Marsh", "Mara Okafor");
    }

    [Fact]
    public void A_group_chat_paste_keeps_the_speaker_and_drops_the_message()
    {
        const string text = """
            Ava Brennan: can we start at 8?
            Cole Marsh: works for me
            Ava Brennan: great, see you there
            Delivered
            """;

        var preview = ImportEngine.ParseText(text, "paste", new ImportOptions());

        preview.Players.Select(p => p.Name).Should().BeEquivalentTo(["Ava Brennan", "Cole Marsh"]);
        preview.Players.Should().AllSatisfy(p => p.Name.Should().NotContain("?"));
    }

    [Fact]
    public void Repeated_names_in_a_chat_become_one_player()
    {
        const string text = """
            Ava Brennan: one
            Ava Brennan: two
            Ava Brennan: three
            """;

        var preview = ImportEngine.ParseText(text, "paste", new ImportOptions());

        // A paste is one person's screen, so the same name three times is one chatty player, not three.
        // ADVERSARIAL-REVIEW-2 M1: the paste board "merges duplicate submissions".
        preview.Players.Should().ContainSingle().Which.Name.Should().Be("Ava Brennan");
        preview.Players.Single().SourceRows.Should().HaveCount(3, "every line that fed the player is kept");
    }

    [Fact]
    public void A_file_does_NOT_merge_two_people_who_share_a_name()
    {
        // The mirror of the test above. In a file, two rows with the same name are two sign-ups until
        // an email or a Discord handle proves otherwise. Fusing them would lose a real player in silence.
        const string text = """
            Name,Email
            Ava Brennan,ava.brennan@example.com
            Ava Brennan,a.brennan2@example.com
            """;

        var preview = ImportEngine.ParseText(text, "signups.csv", new ImportOptions());

        preview.Players.Should().HaveCount(2);
    }

    [Fact]
    public void A_discord_member_paste_keeps_the_handle()
    {
        const string text = """
            Members
            Ava Brennan (ava_b)
            Cole Marsh (cole.marsh)
            Mara Okafor — mara#2231
            Online
            """;

        var preview = ImportEngine.ParseText(text, "paste", new ImportOptions());

        preview.Players.Should().HaveCount(3);
        preview.Players.Select(p => p.DiscordName).Should().BeEquivalentTo(["ava_b", "cole.marsh", "mara#2231"]);
        preview.SourceKind.Should().Be(ImportSourceKind.DiscordList);
    }

    [Fact]
    public void An_email_in_a_paste_is_picked_up()
    {
        const string text = """
            Ava Brennan <ava.brennan@example.com>
            cole.marsh@example.com
            Mara Okafor
            """;

        var preview = ImportEngine.ParseText(text, "paste", new ImportOptions());

        preview.Players.Should().HaveCount(3);
        preview.Players.Single(p => p.Name == "Ava Brennan").Email.Should().Be("ava.brennan@example.com");
        preview.Players.Single(p => p.Email == "cole.marsh@example.com").Name.Should().Be("Cole Marsh");
        preview.Players.Single(p => p.Name == "Mara Okafor").IsPlaceToClaim.Should().BeTrue();
    }

    [Fact]
    public void Like_reply_and_a_timestamp_on_one_line_is_chrome()
    {
        const string text = """
            Ava Brennan
            Like · Reply · 3h
            Cole Marsh
            Like · Reply · 2d
            """;

        var preview = ImportEngine.ParseText(text, "paste", new ImportOptions());

        preview.Players.Select(p => p.Name).Should().Equal("Ava Brennan", "Cole Marsh");
    }
}
