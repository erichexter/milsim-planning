using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Import;

/// <summary>
/// #1002, board C03b: names now, emails later.
///
/// <para>Two ways to claim, and the difference is the point. A player who opens their OWN claim
/// link is in at once, because the leader sent that link to that person. Somebody who picks a name
/// off the shared list waits, because only the leader knows whose name it is.</para>
/// </summary>
public class ClaimByNameTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;
    private string _slug = "";
    // A confirmed account that reads the open list. The list is not for strangers (M7).
    private Person _reader = null!;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync(confirmOwner: true);

        HttpResponseMessage link = await _owner.Client.PostAsync($"api/plans/{_planId}/recruiting/link", null);
        _slug = (await link.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("slug").GetString()!;
        _reader = await ConfirmedAsync();
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    /// <summary>A pasted Going list: names, no addresses. Returns the tokens the leader would DM.</summary>
    private async Task<JsonElement> PasteNamesAsync(params string[] names)
    {
        /* NO HEADER. A pasted Going list is names, one per line. Adding "Name" at the top makes
         * the library import a player called Name, which is what it should do with a pasted
         * list, and it cost me a confusing count of three. */
        string text = string.Join("\n", names) + "\n";
        HttpResponseMessage pre = await _owner.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/import/preview-text", new { text });
        JsonElement body = await pre.Content.ReadFromJsonAsync<JsonElement>();
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/import/commit", body);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<Person> ConfirmedAsync()
    {
        Person p = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(p.Client, p.Email);
        return p;
    }

    [Fact]
    public async Task The_open_places_are_names_and_nothing_else()
    {
        /* This list sits behind a link in a Facebook group. It must not show who has claimed, what
         * their address is, or anything else about the side. */
        await PasteNamesAsync("Omar Haddad", "Tom Reed");

        JsonElement places = await _reader.Client
            .GetFromJsonAsync<JsonElement>($"api/join/{_slug}/places");

        places.GetArrayLength().Should().Be(2);
        string raw = places.GetRawText();
        raw.Should().Contain("Omar Haddad");
        foreach (string leak in new[] { "@", "token", "claimed", "email" })
            raw.ToLowerInvariant().Should().NotContain(leak, $"a stranger must not see {leak}");
    }

    [Fact]
    public async Task A_stranger_who_is_not_signed_in_cannot_read_the_open_places()
    {
        // M7: the names are pasted players. The link sits in a public group.
        await PasteNamesAsync("Omar Haddad");

        // Control: a confirmed account reads the same list, so a 401 below is the gate and not a dead route.
        (await _reader.Client.GetAsync($"api/join/{_slug}/places")).StatusCode.Should().Be(HttpStatusCode.OK);

        using HttpResponseMessage res = await _f.ClientWith(null).GetAsync($"api/join/{_slug}/places");
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await res.Content.ReadAsStringAsync()).Should().NotContain("Omar");
    }

    [Fact]
    public async Task An_unconfirmed_account_cannot_read_the_open_places()
    {
        await PasteNamesAsync("Omar Haddad");
        (_, _, HttpClient unconfirmed, _) = await _f.NewUserAsync();

        using HttpResponseMessage res = await unconfirmed.GetAsync($"api/join/{_slug}/places");
        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        string body = await res.Content.ReadAsStringAsync();
        body.Should().Contain("emailNotConfirmed").And.NotContain("Omar");

        // Same answer for a slug that does not exist: the gate runs first, so no probing for slugs.
        using HttpResponseMessage nope = await unconfirmed.GetAsync("api/join/no-such-link-abc123/places");
        nope.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Picking_your_name_off_the_list_waits_for_a_leader()
    {
        await PasteNamesAsync("Sam Patel");
        Person sam = await ConfirmedAsync();

        JsonElement places = await sam.Client.GetFromJsonAsync<JsonElement>($"api/join/{_slug}/places");
        Guid placeId = places[0].GetProperty("id").GetGuid();

        HttpResponseMessage res = await sam.Client.PostAsJsonAsync(
            $"api/join/{_slug}/places/{placeId}/claim", new { callsign = "PATEL" });
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("needsApproval")
            .GetBoolean().Should().BeTrue();

        EventPlayer row = await _f.DbAsync(async db => await db.EventPlayers.AsNoTracking()
            .FirstAsync(p => p.FactionPlanId == _planId && p.Email == sam.Email));
        row.Status.Should().Be(RosterStatus.WaitingForApproval);
        row.ClaimedByName.Should().BeTrue();
        row.Callsign.Should().Be("PATEL");
    }

    [Fact]
    public async Task Opening_your_own_claim_link_puts_you_on_the_side_at_once()
    {
        /* The control for the test above, and the board's own distinction: "a player who opens
         * their own claim link (you message it to them) is in at once". */
        JsonElement result = await PasteNamesAsync("Rae Lin");
        string token = result.GetProperty("links")[0].GetProperty("token").GetString()!;

        Person rae = await ConfirmedAsync();
        (await rae.Client.PostAsync($"api/claims/{token}", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        EventPlayer row = await _f.DbAsync(async db => await db.EventPlayers.AsNoTracking()
            .FirstAsync(p => p.FactionPlanId == _planId && p.Email == rae.Email));
        row.Status.Should().Be(RosterStatus.OnTheSide, "their own link is the leader vouching for them");
        row.ClaimedByName.Should().BeFalse();
    }

    [Fact]
    public async Task An_unconfirmed_account_cannot_claim_a_name()
    {
        await PasteNamesAsync("Sam Patel");
        Guid placeId = (await _reader.Client
            .GetFromJsonAsync<JsonElement>($"api/join/{_slug}/places"))[0].GetProperty("id").GetGuid();

        await ClaimPathGuard.RefusesAnUnconfirmedAccountAsync(
            "a pasted row claimed by name",
            c => c.PostAsJsonAsync($"api/join/{_slug}/places/{placeId}/claim", new { callsign = "X" }),
            _f);
    }

    [Fact]
    public async Task A_confirmed_account_is_not_refused_by_the_gate()
    {
        // The other half. "Refuses everybody" passes the test above and still breaks the product.
        await PasteNamesAsync("Sam Patel");
        Guid placeId = (await _reader.Client
            .GetFromJsonAsync<JsonElement>($"api/join/{_slug}/places"))[0].GetProperty("id").GetGuid();

        await ClaimPathGuard.AllowsAConfirmedAccountAsync(
            "a pasted row claimed by name",
            c => c.PostAsJsonAsync($"api/join/{_slug}/places/{placeId}/claim", new { callsign = "X" }),
            _f);
    }

    [Fact]
    public async Task Registering_somebody_elses_pasted_address_does_not_hand_you_their_row()
    {
        /* The criterion, and the reason #990 exists: Tracking lets anybody register any address.
         * A row imported WITH an address is only reachable by confirming that address. */
        HttpResponseMessage pre = await _owner.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/import/preview-text",
            new { text = "Name,Email\nDana Ruiz,dana@example.com\n" });
        JsonElement body = await pre.Content.ReadFromJsonAsync<JsonElement>();
        await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/import/commit", body);

        // Somebody registers Dana's address and does NOT confirm it.
        (Guid _, string _, HttpClient impostor, string _) = await _f.NewUserAsync("dana@example.com");

        HttpResponseMessage res = await impostor.GetAsync($"api/plans/{_planId}");
        // Without the code from #990 the row is not theirs.
        res.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);

        EventPlayer row = await _f.DbAsync(async db => await db.EventPlayers.AsNoTracking()
            .FirstAsync(p => p.FactionPlanId == _planId && p.Email == "dana@example.com"));
        row.AccountId.Should().BeNull("nobody has proved they own that address");
    }

    [Fact]
    public async Task A_place_can_only_be_claimed_once()
    {
        await PasteNamesAsync("Sam Patel");
        Guid placeId = (await _reader.Client
            .GetFromJsonAsync<JsonElement>($"api/join/{_slug}/places"))[0].GetProperty("id").GetGuid();

        Person first = await ConfirmedAsync();
        (await first.Client.PostAsJsonAsync($"api/join/{_slug}/places/{placeId}/claim", new { callsign = "A" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        Person second = await ConfirmedAsync();
        HttpResponseMessage res = await second.Client.PostAsJsonAsync(
            $"api/join/{_slug}/places/{placeId}/claim", new { callsign = "B" });

        res.StatusCode.Should().Be(HttpStatusCode.NotFound, "the place is gone from the list");
        (await res.Content.ReadAsStringAsync()).Should().Contain("placeUnavailable");
    }

    [Fact]
    public async Task A_claimed_place_leaves_the_open_list()
    {
        await PasteNamesAsync("Sam Patel", "Tom Reed");
        Guid placeId = (await _reader.Client
            .GetFromJsonAsync<JsonElement>($"api/join/{_slug}/places"))[0].GetProperty("id").GetGuid();

        Person sam = await ConfirmedAsync();
        await sam.Client.PostAsJsonAsync($"api/join/{_slug}/places/{placeId}/claim", new { callsign = "X" });

        JsonElement after = await _reader.Client
            .GetFromJsonAsync<JsonElement>($"api/join/{_slug}/places");
        after.GetArrayLength().Should().Be(1, "a taken name is not offered to the next person");
    }

    [Fact]
    public async Task The_leader_sees_the_name_the_address_and_the_callsign()
    {
        // The criterion: "approver sees name, email, callsign".
        await PasteNamesAsync("Sam Patel");
        Guid placeId = (await _reader.Client
            .GetFromJsonAsync<JsonElement>($"api/join/{_slug}/places"))[0].GetProperty("id").GetGuid();

        Person sam = await ConfirmedAsync();
        await sam.Client.PostAsJsonAsync($"api/join/{_slug}/places/{placeId}/claim", new { callsign = "PATEL" });

        JsonElement view = await _owner.Client.GetFromJsonAsync<JsonElement>(
            $"api/plans/{_planId}/recruiting/places");
        JsonElement row = view.GetProperty("places")[0];

        row.GetProperty("name").GetString().Should().Be("Sam Patel");
        row.GetProperty("email").GetString().Should().Be(sam.Email);
        row.GetProperty("callsign").GetString().Should().Be("PATEL");
        row.GetProperty("status").GetString().Should().Be("needsApproval");
        row.GetProperty("from").GetString().Should().Be("Pasted names", "C03b's FROM column");
    }

    [Fact]
    public async Task Not_him_reopens_the_place_and_keeps_the_name()
    {
        /* The person on the leader's list has not stopped existing because a stranger guessed
         * their name. The place goes back to open, with the name intact. */
        await PasteNamesAsync("Sam Patel");
        Guid placeId = (await _reader.Client
            .GetFromJsonAsync<JsonElement>($"api/join/{_slug}/places"))[0].GetProperty("id").GetGuid();

        Person stranger = await ConfirmedAsync();
        await stranger.Client.PostAsJsonAsync($"api/join/{_slug}/places/{placeId}/claim", new { callsign = "X" });

        (await _owner.Client.DeleteAsync($"api/plans/{_planId}/recruiting/places/{placeId}/claim"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        EventPlayer row = await _f.DbAsync(async db =>
            await db.EventPlayers.AsNoTracking().FirstAsync(p => p.Id == placeId));
        row.Name.Should().Be("Sam Patel");
        row.Email.Should().BeNull();
        row.AccountId.Should().BeNull();
        row.ClaimedAt.Should().BeNull();

        JsonElement open = await _reader.Client
            .GetFromJsonAsync<JsonElement>($"api/join/{_slug}/places");
        open.GetArrayLength().Should().Be(1, "it is offered again");
    }

    [Fact]
    public async Task A_member_of_the_plan_cannot_close_the_open_places()
    {
        /* M2 (#1226): the places list is open to any confirmed account (#1240), so every id is known. Somebody already on the plan
         * claimed each one and every call closed a place for good. */
        await PasteNamesAsync("Omar Haddad", "Tom Reed", "Sam Patel");
        (Person member, _) = await _f.NewPlayerAsync(_planId, name: "Member");
        JsonElement places = await _reader.Client.GetFromJsonAsync<JsonElement>($"api/join/{_slug}/places");
        places.GetArrayLength().Should().Be(3);

        foreach (JsonElement place in places.EnumerateArray())
            await member.Client.PostAsJsonAsync($"api/join/{_slug}/places/{place.GetProperty("id").GetGuid()}/claim",
                new { callsign = "X" });

        (await _reader.Client.GetFromJsonAsync<JsonElement>($"api/join/{_slug}/places"))
            .GetArrayLength().Should().Be(3, "nothing was closed");
        int revoked = await _f.DbAsync(async db =>
            await db.EventPlayers.CountAsync(p => p.FactionPlanId == _planId && p.ClaimRevokedAt != null));
        revoked.Should().Be(0);
    }

    [Fact]
    public async Task A_leader_can_reopen_a_closed_place()
    {
        await PasteNamesAsync("Omar Haddad");
        Guid placeId = (await _reader.Client
            .GetFromJsonAsync<JsonElement>($"api/join/{_slug}/places"))[0].GetProperty("id").GetGuid();
        // A place closed before the fix (or by hand): revoked, never claimed.
        await _f.DbAsync(async db =>
        {
            (await db.EventPlayers.FirstAsync(p => p.Id == placeId)).ClaimRevokedAt = _f.Clock.GetUtcNow();
            return await db.SaveChangesAsync();
        });
        (await _reader.Client.GetFromJsonAsync<JsonElement>($"api/join/{_slug}/places"))
            .GetArrayLength().Should().Be(0, "the control: it is closed");

        (await _owner.Client.DeleteAsync($"api/plans/{_planId}/recruiting/places/{placeId}/claim"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await _reader.Client.GetFromJsonAsync<JsonElement>($"api/join/{_slug}/places"))
            .GetArrayLength().Should().Be(1, "it is offered again");

        // An open place is not reopenable: nothing to undo.
        (await _owner.Client.DeleteAsync($"api/plans/{_planId}/recruiting/places/{placeId}/claim"))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Approving_a_name_claim_puts_them_on_the_side()
    {
        await PasteNamesAsync("Sam Patel");
        Guid placeId = (await _reader.Client
            .GetFromJsonAsync<JsonElement>($"api/join/{_slug}/places"))[0].GetProperty("id").GetGuid();

        Person sam = await ConfirmedAsync();
        await sam.Client.PostAsJsonAsync($"api/join/{_slug}/places/{placeId}/claim", new { callsign = "PATEL" });

        (await _owner.Client.PostAsync($"api/plans/{_planId}/recruiting/approvals/{placeId}", null))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        EventPlayer row = await _f.DbAsync(async db =>
            await db.EventPlayers.AsNoTracking().FirstAsync(p => p.Id == placeId));
        row.Status.Should().Be(RosterStatus.OnTheSide);
    }
}
