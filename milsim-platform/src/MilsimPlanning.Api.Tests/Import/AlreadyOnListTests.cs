using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Import;

/// <summary>
/// #1147, board C03d: a leader pastes the same list twice. The names already waiting as open
/// places are listed and, by default, skipped. "Add them anyway" adds them, because two real
/// people can share a name.
/// </summary>
public class AlreadyOnListTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;

    private const string GoingList = "Omar Haddad\nTom Reed\nSam Patel\nRae Lin\n";

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync(confirmOwner: true);
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private async Task<JsonElement> PreviewAsync(string paste, Person? who = null, Guid? plan = null)
    {
        HttpResponseMessage res = await (who ?? _owner).Client.PostAsJsonAsync(
            $"api/plans/{plan ?? _planId}/import/preview-text", new { text = paste });
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<JsonElement> CommitAsync(JsonElement preview, bool addAnyway = false,
        Person? who = null, Guid? plan = null)
    {
        string q = addAnyway ? "?addAlreadyListed=true" : string.Empty;
        HttpResponseMessage res = await (who ?? _owner).Client.PostAsJsonAsync(
            $"api/plans/{plan ?? _planId}/import/commit{q}", preview);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<JsonElement> PasteAsync(string paste, bool addAnyway = false) =>
        await CommitAsync(await PreviewAsync(paste), addAnyway);

    private static string[] Names(JsonElement el, string prop) =>
        el.GetProperty(prop).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private Task<int> CountAsync(string name) => _f.DbAsync(db =>
        db.EventPlayers.CountAsync(p => p.FactionPlanId == _planId && p.Name == name));

    [Fact]
    public async Task A_second_paste_of_the_same_list_lists_every_name_and_adds_nothing_by_default()
    {
        JsonElement first = await PasteAsync(GoingList);
        first.GetProperty("placesToClaim").GetInt32().Should().Be(4, "the first paste is the control: all four are new");
        Names(first, "skipped").Should().BeEmpty();

        JsonElement again = await PreviewAsync(GoingList);
        Names(again, "alreadyOnList").Should().BeEquivalentTo(
            ["Omar Haddad", "Tom Reed", "Sam Patel", "Rae Lin"],
            "the warning lists the matching names, so the leader can see which ones they are");

        JsonElement result = await CommitAsync(again);
        result.GetProperty("placesToClaim").GetInt32().Should().Be(0);
        Names(result, "skipped").Should().HaveCount(4, "nothing is skipped silently");

        int rows = await _f.DbAsync(db => db.EventPlayers.CountAsync(p => p.FactionPlanId == _planId));
        rows.Should().Be(4, "each name appears once, not twice");
    }

    [Fact]
    public async Task Add_them_anyway_adds_the_names_again_so_two_people_can_share_a_name()
    {
        await PasteAsync(GoingList);
        JsonElement result = await PasteAsync(GoingList, addAnyway: true);

        result.GetProperty("placesToClaim").GetInt32().Should().Be(4);
        Names(result, "skipped").Should().BeEmpty();
        (await CountAsync("Sam Patel")).Should().Be(2);
    }

    [Fact]
    public async Task Skip_these_adds_only_the_names_that_are_new()
    {
        await PasteAsync(GoingList);
        JsonElement result = await PasteAsync(GoingList + "Jo Park\nLee Moss\n");

        result.GetProperty("placesToClaim").GetInt32().Should().Be(2);
        result.GetProperty("links").EnumerateArray().Select(l => l.GetProperty("name").GetString())
            .Should().Equal(["Jo Park", "Lee Moss"], "one claim link for each new place, none for a skipped name");
    }

    [Fact]
    public async Task The_match_trims_the_ends_and_folds_the_case_and_shows_the_name_on_the_list()
    {
        await PasteAsync("Sam Patel\n");
        JsonElement again = await PreviewAsync("  sam PATEL  \n");

        Names(again, "alreadyOnList").Should().Equal(["Sam Patel"], "the leader looks for the name as C03b shows it");
        (await CommitAsync(again)).GetProperty("placesToClaim").GetInt32().Should().Be(0);
        (await CountAsync("Sam Patel")).Should().Be(1);
    }

    [Fact]
    public async Task Two_different_names_do_not_match()
    {
        // Control: names that are close but not equal are two people, and both are added.
        await PasteAsync("Sam Patel\n");
        JsonElement other = await PreviewAsync("Sam Patil\nSam Patel Jr\n");

        Names(other, "alreadyOnList").Should().BeEmpty();
        (await CommitAsync(other)).GetProperty("placesToClaim").GetInt32().Should().Be(2);
    }

    [Fact]
    public async Task A_claimed_place_does_not_match_and_does_not_block_a_new_place()
    {
        await PasteAsync("Sam Patel\nRae Lin\n");
        await _f.DbAsync(db => db.EventPlayers
            .Where(p => p.FactionPlanId == _planId && p.Name == "Sam Patel")
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.ClaimedAt, DateTimeOffset.UtcNow)
                .SetProperty(p => p.Email, "sam@example.com")));

        JsonElement again = await PreviewAsync("Sam Patel\nRae Lin\n");

        /* Rae Lin is the control in the same paste: still open, so still listed. Without her, an
         * empty list passes when the check is broken and matches nothing at all. */
        Names(again, "alreadyOnList").Should().Equal(["Rae Lin"]);
        JsonElement result = await CommitAsync(again);
        result.GetProperty("placesToClaim").GetInt32().Should().Be(1, "a new place for the second Sam Patel");
        (await CountAsync("Sam Patel")).Should().Be(2);
    }

    [Fact]
    public async Task A_withdrawn_place_does_not_match()
    {
        await PasteAsync("Sam Patel\nRae Lin\n");
        await _f.DbAsync(db => db.EventPlayers
            .Where(p => p.FactionPlanId == _planId && p.Name == "Sam Patel")
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.ClaimRevokedAt, DateTimeOffset.UtcNow)));

        Names(await PreviewAsync("Sam Patel\nRae Lin\n"), "alreadyOnList").Should().Equal(["Rae Lin"]);
    }

    [Fact]
    public async Task A_place_on_another_side_does_not_match()
    {
        await PasteAsync("Sam Patel\n");
        (Person other, Guid otherPlan) = await _f.NewPlanAsync(confirmOwner: true);

        JsonElement there = await PreviewAsync("Sam Patel\n", other, otherPlan);
        Names(there, "alreadyOnList").Should().BeEmpty();
        (await CommitAsync(there, who: other, plan: otherPlan)).GetProperty("placesToClaim").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task A_row_with_an_address_is_not_skipped()
    {
        /* A row with an address is most likely the person the place waits for. Skipping it by
         * default would throw the address away. */
        await PasteAsync("Sam Patel\n");
        JsonElement result = await PasteAsync("Name,Email\nSam Patel,sam@example.com\n");

        result.GetProperty("added").GetInt32().Should().Be(1);
        Names(result, "skipped").Should().BeEmpty();
    }

    [Fact]
    public async Task The_commit_matches_the_roster_again_and_does_not_trust_the_list_it_is_sent()
    {
        await PasteAsync(GoingList);
        JsonElement again = await PreviewAsync(GoingList);

        // A browser that sends an empty list still gets the skip. The list is for the leader's eyes.
        string edited = again.GetRawText().Replace(
            again.GetProperty("alreadyOnList").GetRawText(), "[]");
        JsonElement forged = JsonDocument.Parse(edited).RootElement;
        Names(forged, "alreadyOnList").Should().BeEmpty("the edit must really reach the commit");

        (await CommitAsync(forged)).GetProperty("placesToClaim").GetInt32().Should().Be(0);
    }
}
