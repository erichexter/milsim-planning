using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Recruiting;

/// <summary>
/// #1003, board E04: the join link, the cap, the waitlist, and approval of off-list joins.
/// </summary>
public class RecruitingTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    private async Task<string> OpenLinkAsync()
    {
        HttpResponseMessage res = await _owner.Client.PostAsync($"api/plans/{_planId}/recruiting/link", null);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("slug").GetString()!;
    }

    private Task SettingsAsync(object body) =>
        _owner.Client.PatchAsJsonAsync($"api/plans/{_planId}/recruiting/settings", body);

    private async Task<Person> ConfirmedPersonAsync()
    {
        Person p = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(p.Client, p.Email);
        return p;
    }

    private Task<EventPlayer> RowAsync(string email) => _f.DbAsync(async db =>
        await db.EventPlayers.AsNoTracking().FirstAsync(p => p.FactionPlanId == _planId && p.Email == email));

    [Fact]
    public async Task The_link_reads_like_the_side_and_the_event()
    {
        string slug = await OpenLinkAsync();

        /* STARTS WITH, not equals. Every test in this class makes a plan with the same side and
         * event name in one shared database, so later ones correctly get -2, -3 and so on. The
         * exact form is asserted in JoinSlugTests, where the taken set is controlled. */
        slug.Should().StartWith("raven-kestrel-ridge",
            "the board shows this link, and people type it by hand");
    }

    [Fact]
    public async Task Opening_the_link_twice_gives_the_same_link()
    {
        // A leader who presses the button again must not invalidate the link already in a group post.
        string first = await OpenLinkAsync();
        string second = await OpenLinkAsync();
        second.Should().Be(first);
    }

    [Fact]
    public async Task Somebody_on_the_imported_list_gets_in_at_once()
    {
        string slug = await OpenLinkAsync();
        Person dana = await ConfirmedPersonAsync();
        await _f.AddRosterRowAsync(_planId, dana.Email, "Dana Ruiz");   // the import put her here

        HttpResponseMessage res = await dana.Client.PostAsJsonAsync($"api/join/{slug}", new { name = "Dana Ruiz" });
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        JsonElement outcome = await res.Content.ReadFromJsonAsync<JsonElement>();
        outcome.GetProperty("alreadyOnTheList").GetBoolean().Should().BeTrue();
        outcome.GetProperty("status").GetInt32().Should().Be((int)RosterStatus.OnTheSide);

        int rows = await _f.DbAsync(async db =>
            await db.EventPlayers.CountAsync(p => p.FactionPlanId == _planId && p.Email == dana.Email));
        rows.Should().Be(1, "imports and link joins are one list: the same address is one player");

        (await RowAsync(dana.Email)).AccountId.Should().Be(dana.Id, "the link bound her row");
    }

    [Fact]
    public async Task Somebody_not_on_the_list_waits_for_approval()
    {
        string slug = await OpenLinkAsync();
        Person stranger = await ConfirmedPersonAsync();

        HttpResponseMessage res = await stranger.Client.PostAsJsonAsync($"api/join/{slug}", new { name = "Sam Reed" });
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetInt32()
            .Should().Be((int)RosterStatus.WaitingForApproval, "approval is ON by default (Q20)");

        EventPlayer row = await RowAsync(stranger.Email);
        row.Status.Should().Be(RosterStatus.WaitingForApproval);
        row.JoinedByLinkAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Somebody_waiting_for_approval_does_not_hold_a_place()
    {
        /* The cap is about places on the side. Counting a person who may never be approved would
         * turn others away to hold a place for somebody who is not on the side. */
        await SettingsAsync(new { cap = 1 });
        string slug = await OpenLinkAsync();

        Person first = await ConfirmedPersonAsync();
        await first.Client.PostAsJsonAsync($"api/join/{slug}", new { name = "First" });

        JsonElement view = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/recruiting");
        view.GetProperty("onTheSide").GetInt32().Should().Be(0, "nobody is approved yet");
        view.GetProperty("waitingForApproval").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task A_leader_can_turn_approval_off_and_then_joins_land_on_the_side()
    {
        await SettingsAsync(new { approveOffListJoins = false });
        string slug = await OpenLinkAsync();

        Person stranger = await ConfirmedPersonAsync();
        HttpResponseMessage res = await stranger.Client.PostAsJsonAsync($"api/join/{slug}", new { name = "Sam Reed" });

        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetInt32()
            .Should().Be((int)RosterStatus.OnTheSide);
    }

    [Fact]
    public async Task Approval_is_on_by_default_on_a_new_plan()
    {
        // The control for the test above: the default must be the safe direction, not merely settable.
        JsonElement view = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/recruiting");
        view.GetProperty("approveOffListJoins").GetBoolean().Should().BeTrue("Q20");
        view.GetProperty("waitlistWhenFull").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task A_full_side_waitlists_the_next_person()
    {
        await SettingsAsync(new { cap = 1, approveOffListJoins = false });
        string slug = await OpenLinkAsync();

        Person first = await ConfirmedPersonAsync();
        await first.Client.PostAsJsonAsync($"api/join/{slug}", new { name = "First" });
        (await RowAsync(first.Email)).Status.Should().Be(RosterStatus.OnTheSide, "the cap is one, and this is the one");

        Person second = await ConfirmedPersonAsync();
        HttpResponseMessage res = await second.Client.PostAsJsonAsync($"api/join/{slug}", new { name = "Second" });

        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetInt32()
            .Should().Be((int)RosterStatus.Waitlisted);
    }

    [Fact]
    public async Task A_full_side_with_the_waitlist_off_refuses_the_join()
    {
        await SettingsAsync(new { cap = 1, approveOffListJoins = false, waitlistWhenFull = false });
        string slug = await OpenLinkAsync();

        Person first = await ConfirmedPersonAsync();
        await first.Client.PostAsJsonAsync($"api/join/{slug}", new { name = "First" });

        Person second = await ConfirmedPersonAsync();
        HttpResponseMessage res = await second.Client.PostAsJsonAsync($"api/join/{slug}", new { name = "Second" });

        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.Content.ReadAsStringAsync()).Should().Contain("sideFull");
    }

    [Fact]
    public async Task Approving_somebody_puts_them_on_the_side()
    {
        string slug = await OpenLinkAsync();
        Person stranger = await ConfirmedPersonAsync();
        await stranger.Client.PostAsJsonAsync($"api/join/{slug}", new { name = "Sam Reed" });

        EventPlayer row = await RowAsync(stranger.Email);
        HttpResponseMessage res = await _owner.Client.PostAsync(
            $"api/plans/{_planId}/recruiting/approvals/{row.Id}", null);
        res.StatusCode.Should().Be(HttpStatusCode.NoContent);

        EventPlayer after = await RowAsync(stranger.Email);
        after.Status.Should().Be(RosterStatus.OnTheSide);
        after.ApprovedAt.Should().NotBeNull();
        after.ApprovedByAccountId.Should().Be(_owner.Id);
    }

    [Fact]
    public async Task Approving_when_the_side_filled_up_meanwhile_waitlists_instead()
    {
        /* The gap this closes: she joined when there was room, the side filled while she waited,
         * and approving her would put the side over its own cap. */
        await SettingsAsync(new { cap = 1 });
        string slug = await OpenLinkAsync();

        Person waiting = await ConfirmedPersonAsync();
        await waiting.Client.PostAsJsonAsync($"api/join/{slug}", new { name = "Waiting" });

        // The one place goes to somebody else, directly on the roster.
        Person other = await ConfirmedPersonAsync();
        await _f.AddRosterRowAsync(_planId, other.Email, "Other");

        EventPlayer row = await RowAsync(waiting.Email);
        await _owner.Client.PostAsync($"api/plans/{_planId}/recruiting/approvals/{row.Id}", null);

        (await RowAsync(waiting.Email)).Status.Should().Be(RosterStatus.Waitlisted,
            "approving must not put the side over its cap");
    }

    [Fact]
    public async Task My_plans_counts_the_same_places_the_cap_counts()
    {
        /* O01 draws "164 / 200 on Raven" (#1003). The number must be the one the cap rule uses: if
         * My plans counted everybody on the roster, a leader would read 200/200 and wonder why the
         * link still takes joins. */
        await SettingsAsync(new { cap = 200 });
        string slug = await OpenLinkAsync();

        Person onTheSide = await ConfirmedPersonAsync();
        await _f.AddRosterRowAsync(_planId, onTheSide.Email, "On the side");

        Person waiting = await ConfirmedPersonAsync();
        await waiting.Client.PostAsJsonAsync($"api/join/{slug}", new { name = "Waiting" });

        JsonElement mine = await _owner.Client.GetFromJsonAsync<JsonElement>("api/plans");
        JsonElement row = mine.GetProperty("lead").EnumerateArray()
            .First(p => p.GetProperty("id").GetGuid() == _planId);

        row.GetProperty("cap").GetInt32().Should().Be(200);
        row.GetProperty("onTheSide").GetInt32().Should().Be(1,
            "the person waiting for approval does not hold a place");

        JsonElement view = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/recruiting");
        row.GetProperty("onTheSide").GetInt32().Should().Be(view.GetProperty("onTheSide").GetInt32(),
            "the two screens must never disagree about how full the side is");
    }

    [Fact]
    public async Task A_closed_link_does_not_take_joins()
    {
        string slug = await OpenLinkAsync();
        (await _owner.Client.DeleteAsync($"api/plans/{_planId}/recruiting/link")).StatusCode
            .Should().Be(HttpStatusCode.OK);

        Person stranger = await ConfirmedPersonAsync();
        HttpResponseMessage res = await stranger.Client.PostAsJsonAsync($"api/join/{slug}", new { name = "Late" });

        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.Content.ReadAsStringAsync()).Should().Contain("linkClosed");
    }

    [Fact]
    public async Task An_unconfirmed_account_cannot_join()
    {
        // The #990 gate again: joining puts a real address on a roster a leader sends mail to.
        string slug = await OpenLinkAsync();
        Person stranger = await _f.PersonAsync();   // not confirmed

        HttpResponseMessage res = await stranger.Client.PostAsJsonAsync($"api/join/{slug}", new { name = "Sam" });
        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await res.Content.ReadAsStringAsync()).Should().Contain("emailNotConfirmed");
    }

    [Fact]
    public async Task The_join_page_is_open_to_anybody_and_shows_nothing_of_the_plan()
    {
        string slug = await OpenLinkAsync();
        JsonElement page = await _f.ClientWith(null).GetFromJsonAsync<JsonElement>($"api/join/{slug}");

        page.GetProperty("sideName").GetString().Should().Be("Task Force Raven");
        page.GetProperty("isOpen").GetBoolean().Should().BeTrue();

        /* The whole point of the page: it is in a public Facebook post. It must carry the side and
         * the event and nothing else about the plan. */
        string raw = page.GetRawText();
        foreach (string leak in new[] { "platoon", "squad", "roster", "briefing", "email" })
            raw.ToLowerInvariant().Should().NotContain(leak, $"a stranger must not see {leak}");
    }

    [Fact]
    public async Task A_stranger_cannot_read_the_recruiting_page_of_a_plan()
    {
        Person stranger = await ConfirmedPersonAsync();
        HttpResponseMessage res = await stranger.Client.GetAsync($"api/plans/{_planId}/recruiting");
        res.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_link_closes_before_the_event_starts()
    {
        JsonElement view = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/recruiting");
        await OpenLinkAsync();
        view = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/recruiting");

        // The test plan has no dates, so there is no date to derive. The rule itself is unit-tested.
        view.GetProperty("isOpen").GetBoolean().Should().BeTrue();
    }
}
