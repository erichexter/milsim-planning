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

    /// <summary>Two squads, a squad leader in the first, and one member in each squad.</summary>
    private async Task<(Person Leader, string Mine, string Theirs)> TwoSquadsAsync(UnitRole leaderRole = UnitRole.SquadLeader)
    {
        (Guid platoonId, Guid squadA) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        Guid squadB = await _f.DbAsync(async db =>
        {
            var s = new Squad { PlatoonId = platoonId, Name = "1-2 Cobra", Order = 2 };
            db.Squads.Add(s);
            await db.SaveChangesAsync();
            return s.Id;
        });
        (Person leader, Guid leaderRow) = await _f.NewPlayerAsync(_planId, name: "Squad leader", unit: leaderRole);
        Guid mine = await _f.AddRosterRowAsync(_planId, "mine@example.com", "Mina Same");
        Guid theirs = await _f.AddRosterRowAsync(_planId, "theirs@example.com", "Theo Other");
        await _f.DbAsync(async db =>
        {
            foreach ((Guid id, Guid squad) in new[] { (leaderRow, squadA), (mine, squadA), (theirs, squadB) })
            {
                EventPlayer r = await db.EventPlayers.FirstAsync(p => p.Id == id);
                r.SquadId = squad;
                r.PlatoonId = platoonId;
            }
            return await db.SaveChangesAsync();
        });
        return (leader, "mine@example.com", "theirs@example.com");
    }

    [Fact]
    public async Task A_squad_leader_sees_the_addresses_of_their_own_squad_only()
    {
        // M5 (#1226): the board says "own unit, email only". Another squad's address stays hidden.
        (Person sl, string mine, string theirs) = await TwoSquadsAsync();

        JsonElement page = await ListAsync(sl);

        page.GetProperty("showsEmails").GetBoolean().Should().BeTrue();
        page.GetRawText().Should().Contain(mine, "the control: their own squad is shown");
        page.GetRawText().Should().NotContain(theirs, "another squad's address is not theirs to read");
        page.GetRawText().Should().Contain("Theo Other", "the name is on the side roster like any player's view");
    }

    [Fact]
    public async Task A_squad_leader_cannot_search_for_another_squads_address()
    {
        (Person sl, string mine, string theirs) = await TwoSquadsAsync();

        (await ListAsync(sl, $"?search={theirs}")).GetProperty("matching").GetInt32().Should().Be(0);
        (await ListAsync(sl, $"?search={mine}")).GetProperty("matching").GetInt32().Should().Be(1, "the control");
    }

    [Fact]
    public async Task A_platoon_leader_sees_the_addresses_of_their_platoon()
    {
        (Person pl, string mine, string theirs) = await TwoSquadsAsync(UnitRole.PlatoonLeader);
        // A second platoon whose member the platoon leader must not read.
        (_, Guid otherSquad) = await _f.AddUnitsAsync(_planId, "2nd Platoon", "2-1 Wolf");
        Guid far = await _f.AddRosterRowAsync(_planId, "far@example.com", "Fay Away");
        await _f.DbAsync(async db =>
        {
            EventPlayer r = await db.EventPlayers.FirstAsync(p => p.Id == far);
            Squad s = await db.Squads.FirstAsync(q => q.Id == otherSquad);
            r.SquadId = s.Id;
            r.PlatoonId = s.PlatoonId;
            return await db.SaveChangesAsync();
        });

        string raw = (await ListAsync(pl)).GetRawText();

        raw.Should().Contain(mine).And.Contain(theirs, "both squads are in their platoon");
        raw.Should().NotContain("far@example.com");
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
    public async Task A_player_sees_only_rows_that_hold_a_place_and_no_status_or_account_id()
    {
        /* M4 (#1226): a roster reply to a plain player carried the people a leader turned away and
         * the people still waiting, plus every account id. Each status gets its own assertion. */
        await AddAsync("ok@example.com", "On Side Olga");
        await AddAsync("wait@example.com", "Waiting Wes", RosterStatus.WaitingForApproval);
        await AddAsync("list@example.com", "Wait Listed", RosterStatus.Waitlisted);
        await AddAsync("lapsed@example.com", "Declined Dee", RosterStatus.Lapsed);
        await AddAsync("offered@example.com", "Offered Ola", RosterStatus.Offered);
        (Person player, _) = await _f.NewPlayerAsync(_planId, name: "Player");

        JsonElement page = await ListAsync(player);
        string raw = page.GetRawText();

        raw.Should().Contain("On Side Olga", "the control: a placed person is shown");
        foreach (string hidden in new[] { "Waiting Wes", "Wait Listed", "Declined Dee", "Offered Ola" })
            raw.Should().NotContain(hidden);
        raw.ToLowerInvariant().Should().NotContain("waitingforapproval")
            .And.NotContain("lapsed");
        page.GetProperty("counts").GetProperty("waitingApproval").GetInt32().Should().Be(0);
        page.GetProperty("counts").GetProperty("waitlisted").GetInt32().Should().Be(0);
        foreach (JsonElement row in page.GetProperty("players").EnumerateArray())
        {
            row.TryGetProperty("accountIdForRole", out JsonElement id).Should().BeTrue();
            id.ValueKind.Should().Be(JsonValueKind.Null);
        }
    }

    [Fact]
    public async Task A_player_cannot_open_the_waiting_tab()
    {
        await AddAsync("wait@example.com", "Waiting Wes", RosterStatus.WaitingForApproval);
        (Person player, _) = await _f.NewPlayerAsync(_planId, name: "Player");

        (await ListAsync(player, "?tab=waitingApproval")).GetRawText().Should().NotContain("Waiting Wes");
        (await ListAsync(_owner, "?tab=waitingApproval")).GetRawText().Should().Contain("Waiting Wes", "the control");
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

    // ---- #1082: R01 column sort (Review 2 Minor 24) ----

    private static readonly string[] Sorted = ["Ann Able", "Ben Bell", "Cal Cole", "Dee Dunn", "Zed Owner"];

    /// <summary>
    /// Five rows with a value missing in each column, two rows that tie on team, and the owner on
    /// the roster as "Zed Owner" so the role sort has a faction leader to put first.
    /// </summary>
    private async Task SortRowsAsync()
    {
        Guid plt2 = (await _f.AddUnitsAsync(_planId, "2nd Plt", "2-1")).SquadId;
        Guid plt10 = await _f.DbAsync(async db =>
        {
            /* "10th Plt" sorts before "2nd Plt" as text. The unit sort must follow the order the
             * leader set, so this platoon is second in order and first in the alphabet. */
            var p = new Platoon { FactionPlanId = _planId, Name = "10th Plt", Order = 2 };
            var sq = new Squad { Platoon = p, Name = "10-1", Order = 1 };
            db.Platoons.Add(p);
            db.Squads.Add(sq);
            await db.SaveChangesAsync();
            return sq.Id;
        });
        var rows = new (string Name, string? Callsign, string? Team, Guid? Squad, UnitRole Role, bool Confirmed, Guid? Account)[]
        {
            ("Cal Cole", "ALPHA", "Bravo-6", plt10, UnitRole.Player, true, null),
            ("Ann Able", null, "Hill Country", null, UnitRole.SquadLeader, false, null),
            ("Dee Dunn", "CHARLIE", null, plt2, UnitRole.PlatoonLeader, true, null),
            ("Ben Bell", "BRAVO", "Bravo-6", plt2, UnitRole.Player, false, null),
            ("Zed Owner", "ZULU", "Hill Country", null, UnitRole.Player, true, _owner.Id),
        };
        foreach (var r in rows)
        {
            Guid id = await _f.AddRosterRowAsync(_planId, $"{r.Name.Replace(' ', '.')}@example.com", r.Name,
                r.Callsign, r.Role, r.Account);
            await _f.DbAsync(async db =>
            {
                EventPlayer row = await db.EventPlayers.FirstAsync(p => p.Id == id);
                row.TeamAffiliation = r.Team;
                row.Status = RosterStatus.OnTheSide;
                if (r.Squad is Guid sq)
                {
                    row.SquadId = sq;
                    row.PlatoonId = (await db.Squads.FirstAsync(x => x.Id == sq)).PlatoonId;
                }
                if (r.Confirmed && row.AccountId == null) row.AccountId = Guid.NewGuid();
                return await db.SaveChangesAsync();
            });
        }
    }

    /// <summary>The names, in the order the server returned them, of the rows this test made.</summary>
    private async Task<string[]> NamesAsync(Person who, string query) =>
        (await ListAsync(who, query)).GetProperty("players").EnumerateArray()
            .Select(p => p.GetProperty("name").GetString()!)
            .Where(n => Sorted.Contains(n))
            .ToArray();

    [Theory]
    [InlineData("", "Ann Able,Ben Bell,Cal Cole,Dee Dunn,Zed Owner")]
    [InlineData("?sort=player&dir=desc", "Zed Owner,Dee Dunn,Cal Cole,Ben Bell,Ann Able")]
    // Empty last in both directions: Ann has no callsign.
    [InlineData("?sort=callsign", "Cal Cole,Ben Bell,Dee Dunn,Zed Owner,Ann Able")]
    [InlineData("?sort=callsign&dir=desc", "Zed Owner,Dee Dunn,Ben Bell,Cal Cole,Ann Able")]
    // Ben and Cal tie on Bravo-6, Ann and Zed on Hill Country: the name breaks the tie.
    [InlineData("?sort=team", "Ben Bell,Cal Cole,Ann Able,Zed Owner,Dee Dunn")]
    [InlineData("?sort=team&dir=desc", "Ann Able,Zed Owner,Ben Bell,Cal Cole,Dee Dunn")]
    // The leader's unit order (2nd Plt before 10th Plt), not the alphabet; "Not assigned" last.
    [InlineData("?sort=unit", "Ben Bell,Dee Dunn,Cal Cole,Ann Able,Zed Owner")]
    [InlineData("?sort=unit&dir=desc", "Cal Cole,Ben Bell,Dee Dunn,Ann Able,Zed Owner")]
    // The role the column prints: faction leader, platoon leader, squad leader, then players.
    [InlineData("?sort=role", "Zed Owner,Dee Dunn,Ann Able,Ben Bell,Cal Cole")]
    [InlineData("?sort=role&dir=desc", "Ben Bell,Cal Cole,Ann Able,Dee Dunn,Zed Owner")]
    // Unconfirmed first: those are the rows a leader has to chase.
    [InlineData("?sort=email", "Ann Able,Ben Bell,Cal Cole,Dee Dunn,Zed Owner")]
    [InlineData("?sort=email&dir=desc", "Cal Cole,Dee Dunn,Zed Owner,Ann Able,Ben Bell")]
    public async Task Every_column_sorts_both_ways_and_ties_keep_the_name_order(string query, string expected)
    {
        await SortRowsAsync();

        (await NamesAsync(_owner, query)).Should().Equal(expected.Split(','));
    }

    [Fact]
    public async Task The_sort_runs_over_the_whole_roster_and_not_one_page()
    {
        /* A side has 300 players and the page holds 50. A sort of one page in the browser shows
         * "A to Z" of the first 50 only. Here the page holds 2, so a page-local sort would give
         * Cal (first by name) on page 1. Paging must also never skip or repeat a row. */
        await SortRowsAsync();

        string[] all = (await NamesAsync(_owner, "?sort=callsign&perPage=2&page=1"))
            .Concat(await NamesAsync(_owner, "?sort=callsign&perPage=2&page=2"))
            .Concat(await NamesAsync(_owner, "?sort=callsign&perPage=2&page=3"))
            .ToArray();

        all.Should().Equal("Cal Cole", "Ben Bell", "Dee Dunn", "Zed Owner", "Ann Able");
    }

    [Fact]
    public async Task A_player_cannot_read_who_confirmed_from_the_email_sort()
    {
        /* A player's view prints no email state. If the email sort still ordered their rows by it,
         * the row order would tell them who has not confirmed. Control: the owner's same sort does
         * put the unconfirmed first. */
        await SortRowsAsync();
        (Person player, _) = await _f.NewPlayerAsync(_planId, name: "Player");

        (await NamesAsync(_owner, "?sort=email&dir=desc")).Should().Equal(
            ["Cal Cole", "Dee Dunn", "Zed Owner", "Ann Able", "Ben Bell"], "the control: staff sort by it");
        (await NamesAsync(player, "?sort=email&dir=desc")).Should().Equal(
            ["Zed Owner", "Dee Dunn", "Cal Cole", "Ben Bell", "Ann Able"], "a player gets the plain name order");
    }

    /// <summary>
    /// <paramref name="count"/> rows named "Person 001" up, all on one team, so a sort by team is
    /// one long tie. Straight into the database in one save: 120 calls would only make it slow.
    /// </summary>
    private Task AddPeopleAsync(int count, string prefix = "Person", RosterStatus status = RosterStatus.OnTheSide) =>
        _f.DbAsync(async db =>
        {
            for (int i = 1; i <= count; i++)
            {
                db.EventPlayers.Add(new EventPlayer
                {
                    FactionPlanId = _planId, Email = $"{prefix.ToLowerInvariant()}{i:D3}@example.com",
                    Name = $"{prefix} {i:D3}", TeamAffiliation = "Bravo-6", Status = status,
                    AccountId = Guid.NewGuid(),
                });
            }
            return await db.SaveChangesAsync();
        });

    /// <summary>Every name on pages 1 to 4 at the default page size, in the order they came.</summary>
    private async Task<List<string>> AllPagesAsync(Person who, string query)
    {
        var names = new List<string>();
        for (int page = 1; page <= 4; page++)
        {
            JsonElement body = await ListAsync(who, $"?page={page}{query}");
            body.GetProperty("perPage").GetInt32().Should().Be(50, "R01 pages 50 rows at a time");
            body.GetProperty("page").GetInt32().Should().Be(page);
            names.AddRange(body.GetProperty("players").EnumerateArray().Select(p => p.GetProperty("name").GetString()!));
        }
        return names;
    }

    [Theory]
    [InlineData("")]
    // Every row is on Bravo-6: the whole sort is one tie, the case where an unstable order would
    // skip or repeat rows between pages.
    [InlineData("&sort=team")]
    [InlineData("&sort=team&dir=desc")]
    public async Task Three_pages_of_120_people_show_every_person_once(string query)
    {
        /* #1348: the page sent no page number, so a side of more than 50 saw only the first 50.
         * The server must hand out every row exactly once over the pages the pager walks. */
        await AddPeopleAsync(120);

        List<string> names = await AllPagesAsync(_owner, query);
        List<string> people = names.Where(n => n.StartsWith("Person ", StringComparison.Ordinal)).ToList();

        people.Should().HaveCount(120).And.OnlyHaveUniqueItems();
        people.Should().BeEquivalentTo(Enumerable.Range(1, 120).Select(i => $"Person {i:D3}"));
        (await ListAsync(_owner, $"?page=3{query}")).GetProperty("players").GetArrayLength()
            .Should().BeGreaterThan(0, "page 3 holds the last rows").And.BeLessThan(50);
    }

    [Fact]
    public async Task A_player_paging_the_roster_never_reaches_a_row_that_holds_no_place()
    {
        /* Paging must not open a way round #1226: a waiting or waitlisted row stays a staff row on
         * every page, and the player's count of matches does not include it. Control: the owner
         * sees the same rows on the same pages. */
        await AddPeopleAsync(120);
        await AddPeopleAsync(3, "Held", RosterStatus.WaitingForApproval);
        await AddPeopleAsync(3, "Queued", RosterStatus.Waitlisted);
        (Person player, _) = await _f.NewPlayerAsync(_planId, name: "Player");

        List<string> staff = await AllPagesAsync(_owner, "");
        staff.Count(n => n.StartsWith("Held ", StringComparison.Ordinal) || n.StartsWith("Queued ", StringComparison.Ordinal))
            .Should().Be(6, "the control: staff see them");

        List<string> seen = await AllPagesAsync(player, "");
        seen.Should().NotContain(n => n.StartsWith("Held ", StringComparison.Ordinal) || n.StartsWith("Queued ", StringComparison.Ordinal));
        seen.Count(n => n.StartsWith("Person ", StringComparison.Ordinal)).Should().Be(120, "the player still pages the whole side");
        (await ListAsync(player, "?page=3")).GetProperty("matching").GetInt32().Should().Be(seen.Count);
    }

    [Theory]
    [InlineData("", "amy low,Bob Up,Cy Up")]
    [InlineData("?dir=desc", "Cy Up,Bob Up,amy low")]
    [InlineData("?sort=callsign", "Bob Up,amy low,Cy Up")]
    [InlineData("?sort=team", "Bob Up,amy low,Cy Up")]
    public async Task The_sort_does_not_put_lower_case_after_Z(string query, string expected)
    {
        /* Second review of #1082. Postgres on Alpine compares text byte by byte, so every capital
         * came before every small letter: "Lima" before "kilo", "Bravo-6" before "alpha". Names
         * pasted from a group chat are often all small letters. A leader who sorts A to Z must
         * not find them under Z. */
        string[] mine = ["amy low", "Bob Up", "Cy Up"];
        var rows = new (string Name, string Callsign, string Team)[]
        {
            ("amy low", "kilo", "Bravo-6"),
            ("Bob Up", "ALPHA", "alpha"),
            ("Cy Up", "Lima", "charlie"),
        };
        foreach (var r in rows)
        {
            Guid id = await _f.AddRosterRowAsync(_planId, $"{r.Name.Replace(' ', '.')}@example.com", r.Name, r.Callsign);
            await _f.DbAsync(async db =>
            {
                EventPlayer row = await db.EventPlayers.FirstAsync(p => p.Id == id);
                row.TeamAffiliation = r.Team;
                row.Status = RosterStatus.OnTheSide;
                return await db.SaveChangesAsync();
            });
        }

        string[] names = (await ListAsync(_owner, query)).GetProperty("players").EnumerateArray()
            .Select(p => p.GetProperty("name").GetString()!)
            .Where(n => mine.Contains(n))
            .ToArray();

        names.Should().Equal(expected.Split(','));
    }
}
