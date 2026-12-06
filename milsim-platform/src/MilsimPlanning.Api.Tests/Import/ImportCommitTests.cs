using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Import;

/// <summary>
/// #1000, the commit half: an import becomes roster rows, and a row with no address becomes a place
/// to claim with a link.
/// </summary>
public class ImportCommitTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync(confirmOwner: true);
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private async Task<JsonElement> CommitAsync(string paste, HttpStatusCode expect = HttpStatusCode.OK)
    {
        HttpResponseMessage preview = await _owner.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/import/preview-text", new { text = paste });
        preview.StatusCode.Should().Be(HttpStatusCode.OK, "the preview must work before the commit means anything");

        JsonElement body = await preview.Content.ReadFromJsonAsync<JsonElement>();
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/import/commit", body);
        res.StatusCode.Should().Be(expect);
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task A_row_with_no_address_becomes_a_place_to_claim_with_one_link()
    {
        JsonElement result = await CommitAsync("Name,Email\nDana Ruiz,\nSam Reed,sam@example.com\n");

        result.GetProperty("placesToClaim").GetInt32().Should().Be(1);
        result.GetProperty("added").GetInt32().Should().Be(1);

        JsonElement links = result.GetProperty("links");
        links.GetArrayLength().Should().Be(1, "one place, one link");
        links[0].GetProperty("name").GetString().Should().Be("Dana Ruiz");
        links[0].GetProperty("token").GetString().Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task The_token_is_never_stored_only_its_hash()
    {
        JsonElement result = await CommitAsync("Name,Email\nDana Ruiz,\n");
        string token = result.GetProperty("links")[0].GetProperty("token").GetString()!;

        EventPlayer place = await _f.DbAsync(async db =>
            await db.EventPlayers.AsNoTracking().FirstAsync(p => p.FactionPlanId == _planId && p.Email == null));

        place.ClaimTokenHash.Should().NotBe(token, "storing the token would make the database a list of passwords");
        place.ClaimTokenHash.Should().Be(EventPlayerClaim.Hash(token));

        /* The whole row, as text, must not contain the token anywhere. A column added later that
         * happens to keep the raw value would pass the assertion above and still leak. */
        string everything = JsonSerializer.Serialize(place);
        everything.Should().NotContain(token);
    }

    [Fact]
    public async Task Running_the_same_import_twice_does_not_duplicate_a_person()
    {
        const string paste = "Name,Email\nSam Reed,sam@example.com\n";
        await CommitAsync(paste);
        JsonElement again = await CommitAsync(paste);

        again.GetProperty("added").GetInt32().Should().Be(0);
        again.GetProperty("updated").GetInt32().Should().Be(1);

        int rows = await _f.DbAsync(async db =>
            await db.EventPlayers.CountAsync(p => p.FactionPlanId == _planId));
        rows.Should().Be(1, "a leader re-exports the ticket list after more sales; the same people come back");
    }

    [Fact]
    public async Task A_phone_number_and_a_buyer_address_never_reach_the_roster()
    {
        /* THE PRIVACY DRAFT (site-factory#42) TELLS PEOPLE THAT A ROSTER HOLDS A NAME, AN EMAIL
         * ADDRESS, A CALLSIGN, A TEAM, A ROLE AND A UNIT, AND NOTHING ELSE. A NEW PERSISTED FIELD
         * IS A POLICY CHANGE FIRST.
         *
         * A ticket export carries more than that. The import library parses a phone number and the
         * buyer's address because a leader needs them to MATCH rows, and then they must be dropped.
         * This test is the thing that notices if a later change starts keeping them. */
        const string paste =
            "Name,Email,Phone,Buyer Email,Ticket Number\n" +
            "Sam Reed,sam@example.com,555-0142,buyer@example.com,TKT-9931\n";

        /* FIRST, PROVE THE DATA REALLY ARRIVES. Without this the test passes when the parser never
         * read those columns, which is a pass for the wrong reason: "it did not persist" means
         * nothing if it was never there. I wrote exactly that version first, and the phone number
         * caught it: the library maps a Phone column to DoNotImport, so phone is always null here
         * and asserting on it proved nothing. The buyer address and the ticket number DO arrive. */
        HttpResponseMessage pre = await _owner.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/import/preview-text", new { text = paste });
        JsonElement row0 = (await pre.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("players")[0];
        row0.GetProperty("buyerEmail").GetString().Should().Be("buyer@example.com",
            "if this is null the test below cannot fail, whatever the commit does");
        row0.GetProperty("ticketNumber").GetString().Should().Be("TKT-9931",
            "same guard: the value must exist at the commit boundary");

        await CommitAsync(paste);

        EventPlayer saved = await _f.DbAsync(async db =>
            await db.EventPlayers.AsNoTracking().FirstAsync(p => p.FactionPlanId == _planId));

        string row = JsonSerializer.Serialize(saved);
        row.Should().NotContain("buyer@example.com", "the buyer is often not the player, and is not on the roster");
        row.Should().NotContain("TKT-9931", "a ticket number belongs to the ticket vendor, not to us");

        /* The phone number has a SECOND defence, one layer earlier: the library maps a Phone column
         * to DoNotImport, so it never reaches a PlayerRow at all. Asserting its absence from the
         * saved row would pass even if this service kept every field it was given, so the real
         * assertion is about the mapping. */
        JsonElement cols = (await (await _owner.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/import/preview-text", new { text = paste }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("columns");
        JsonElement phone = cols.EnumerateArray().First(c => c.GetProperty("sourceColumn").GetString() == "Phone");
        phone.GetProperty("field").GetInt32().Should().Be(0, "RosterField.DoNotImport: a phone is dropped at mapping");

        saved.Email.Should().Be("sam@example.com", "the player's own address IS on the list");
        saved.Name.Should().Be("Sam Reed");
    }

    [Fact]
    public async Task A_stranger_cannot_commit_an_import_to_someone_elses_plan()
    {
        // The positive control is every other test here: the owner's commit returns 200.
        Person stranger = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(stranger.Client, stranger.Email);

        HttpResponseMessage preview = await _owner.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/import/preview-text", new { text = "Name,Email\nSam Reed,sam@example.com\n" });
        JsonElement body = await preview.Content.ReadFromJsonAsync<JsonElement>();

        HttpResponseMessage res = await stranger.Client.PostAsJsonAsync($"api/plans/{_planId}/import/commit", body);
        res.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden);

        int rows = await _f.DbAsync(async db =>
            await db.EventPlayers.CountAsync(p => p.FactionPlanId == _planId));
        rows.Should().Be(0, "nothing was written");
    }
}
