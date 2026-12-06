using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Roster;

/// <summary>
/// #1007, board R01: the roster, its filters, and who may see an address.
/// </summary>
public class RosterListTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    private Task<JsonElement> ListAsync(Person who, string query = "") =>
        who.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/roster{query}")!;

    private async Task AddAsync(string email, string name, RosterStatus status = RosterStatus.OnTheSide,
                                bool joinedByLink = false, bool confirmed = true)
    {
        Guid rowId = await _f.AddRosterRowAsync(_planId, email, name);
        await _f.DbAsync(async db =>
        {
            EventPlayer row = await db.EventPlayers.FirstAsync(p => p.Id == rowId);
            row.Status = status;
            if (joinedByLink) row.JoinedByLinkAt = DateTimeOffset.UtcNow;
            if (confirmed) row.AccountId = Guid.NewGuid();
            return await db.SaveChangesAsync();
        });
    }

    [Fact]
    public async Task A_leader_sees_the_addresses()
    {
        // The control for every hiding test below.
        await AddAsync("dana@example.com", "Dana Ruiz");

        JsonElement page = await ListAsync(_owner);
        page.GetProperty("showsEmails").GetBoolean().Should().BeTrue();
        page.GetProperty("players")[0].GetProperty("email").GetString().Should().Be("dana@example.com");
    }

    [Fact]
    public async Task A_player_sees_the_roster_without_the_addresses()
    {
        /* R01 says it under the heading: "Emails are shown to co-leaders and unit leaders only."
         * A side has hundreds of players and every one can read the roster. */
        await AddAsync("dana@example.com", "Dana Ruiz");
        (Person player, _) = await _f.NewPlayerAsync(_planId, name: "Player");

        JsonElement page = await ListAsync(player);

        page.GetProperty("showsEmails").GetBoolean().Should().BeFalse();
        page.GetRawText().Should().NotContain("dana@example.com", "a roster is not a mailing list");
        page.GetProperty("players").GetArrayLength().Should().BeGreaterThan(0, "they still see who is on the side");
    }

    [Fact]
    public async Task A_squad_leader_does_see_the_addresses()
    {
        // The board says co-leaders AND unit leaders. A squad leader emails their own squad.
        await AddAsync("dana@example.com", "Dana Ruiz");
        (Person sl, _) = await _f.NewPlayerAsync(_planId, name: "Squad leader", unit: UnitRole.SquadLeader);

        JsonElement page = await ListAsync(sl);
        page.GetProperty("showsEmails").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task A_player_cannot_search_for_an_address_either()
    {
        /* Letting them type a guess and watch the count change hands back exactly what the column
         * hides. */
        await AddAsync("dana@example.com", "Dana Ruiz");
        (Person player, _) = await _f.NewPlayerAsync(_planId, name: "Player");

        JsonElement page = await ListAsync(player, "?search=dana@example.com");
        page.GetProperty("matching").GetInt32().Should().Be(0, "the address is not searchable by a player");

        JsonElement asLeader = await ListAsync(_owner, "?search=dana@example.com");
        asLeader.GetProperty("matching").GetInt32().Should().Be(1, "the control: a leader can");
    }

    [Fact]
    public async Task The_tabs_count_what_the_board_counts()
    {
        await AddAsync("a@example.com", "A");
        await AddAsync("b@example.com", "B", joinedByLink: true);
        await AddAsync("c@example.com", "C", RosterStatus.WaitingForApproval, joinedByLink: true);
        await AddAsync("d@example.com", "D", confirmed: false);

        JsonElement counts = (await ListAsync(_owner)).GetProperty("counts");
        counts.GetProperty("all").GetInt32().Should().Be(4);
        counts.GetProperty("joinedByLink").GetInt32().Should().Be(2);
        counts.GetProperty("waitingApproval").GetInt32().Should().Be(1);
        counts.GetProperty("emailNotConfirmed").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task The_joined_by_link_filter_returns_only_those()
    {
        await AddAsync("a@example.com", "A");
        await AddAsync("b@example.com", "B", joinedByLink: true);

        JsonElement page = await ListAsync(_owner, "?tab=joinedByLink");
        page.GetProperty("players").GetArrayLength().Should().Be(1);
        page.GetProperty("players")[0].GetProperty("name").GetString().Should().Be("B");
    }

    [Fact]
    public async Task The_waiting_approval_filter_returns_only_those()
    {
        await AddAsync("a@example.com", "A");
        await AddAsync("b@example.com", "B", RosterStatus.WaitingForApproval);

        JsonElement page = await ListAsync(_owner, "?tab=waitingApproval");
        page.GetProperty("players").GetArrayLength().Should().Be(1);
        page.GetProperty("players")[0].GetProperty("name").GetString().Should().Be("B");
    }

    [Fact]
    public async Task An_unconfirmed_row_is_marked()
    {
        await AddAsync("d@example.com", "D", confirmed: false);

        JsonElement row = (await ListAsync(_owner)).GetProperty("players")[0];
        row.GetProperty("emailConfirmed").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task An_unclaimed_place_is_not_on_the_roster()
    {
        /* It has nobody behind it. A leader counting heads must not count names nobody has taken;
         * those live on C03b. */
        await AddAsync("a@example.com", "A");
        await _f.DbAsync(async db =>
        {
            db.EventPlayers.Add(new EventPlayer
            {
                FactionPlanId = _planId, Email = null, Name = "Unclaimed place",
                ClaimTokenHash = "X", ClaimTokenExpiresAt = DateTimeOffset.UtcNow.AddDays(30),
            });
            return await db.SaveChangesAsync();
        });

        JsonElement page = await ListAsync(_owner);
        page.GetProperty("counts").GetProperty("all").GetInt32().Should().Be(1);
        page.GetRawText().Should().NotContain("Unclaimed place");
    }

    [Fact]
    public async Task A_co_leader_reads_as_a_co_leader_and_not_as_a_player()
    {
        /* R01 and R06 show ONE role column, and for staff it shows their plan role. The first
         * version of this screen rendered the unit role, so the faction leader read as "Player"
         * in the screenshot filed against the board. */

        // A plan owner is not a roster row until somebody puts them on it, so put them on it.
        Guid rowId = await _f.AddRosterRowAsync(_planId, _owner.Email, "Chris Tan");
        await _f.DbAsync(async db =>
        {
            EventPlayer row = await db.EventPlayers.FirstAsync(p => p.Id == rowId);
            row.AccountId = _owner.Id;
            return await db.SaveChangesAsync();
        });

        JsonElement owner = (await ListAsync(_owner)).GetProperty("players")[0];
        owner.GetProperty("name").GetString().Should().Be("Chris Tan", "the row under test is theirs");
        owner.GetProperty("unitRole").GetString().Should().Be("FactionLeader",
            "the person who made the plan leads it, whatever squad they sit in");
    }

    [Fact]
    public async Task A_player_who_is_not_staff_keeps_their_unit_role()
    {
        // The control. Without it, "everyone is a faction leader" passes the test above.
        await AddAsync("dana@example.com", "Dana Ruiz");

        JsonElement page = await ListAsync(_owner, "?search=Dana");
        page.GetProperty("players")[0].GetProperty("unitRole").GetString()
            .Should().NotBe("FactionLeader").And.NotBe("CoLeader");
    }

    [Fact]
    public async Task The_export_is_staff_only_and_carries_the_addresses()
    {
        await AddAsync("dana@example.com", "Dana Ruiz");

        HttpResponseMessage ok = await _owner.Client.GetAsync($"api/plans/{_planId}/roster/export.csv");
        ok.StatusCode.Should().Be(HttpStatusCode.OK);
        string csv = await ok.Content.ReadAsStringAsync();
        csv.Should().StartWith("Name,Email,Callsign");
        csv.Should().Contain("dana@example.com");

        (Person player, _) = await _f.NewPlayerAsync(_planId, name: "Player");
        HttpResponseMessage refused = await player.Client.GetAsync($"api/plans/{_planId}/roster/export.csv");
        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden,
            "the export is every address in one file");
    }

    [Fact]
    public async Task A_callsign_that_looks_like_a_formula_cannot_run_in_a_spreadsheet()
    {
        /* Excel reads a leading = as a formula, so a roster a leader opens on their own machine
         * would execute whatever a player typed. */
        Guid rowId = await _f.AddRosterRowAsync(_planId, "x@example.com", "X", callsign: "=cmd|'/c calc'!A1");

        string csv = await (await _owner.Client.GetAsync($"api/plans/{_planId}/roster/export.csv"))
            .Content.ReadAsStringAsync();

        csv.Should().NotContain(",=cmd", "a formula must not start a field");
        csv.Should().Contain("'=cmd", "it is quoted as text instead");
        rowId.Should().NotBeEmpty();
    }

    [Fact]
    public async Task A_stranger_sees_nothing()
    {
        await AddAsync("a@example.com", "A");
        Person stranger = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(stranger.Client, stranger.Email);

        HttpResponseMessage res = await stranger.Client.GetAsync($"api/plans/{_planId}/roster");
        res.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden);
    }
}
