using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Staff;

/// <summary>
/// #1011, Q21: a co-leader asks to take a side over, and 72 hours of silence hands it to them.
///
/// <para>S03: "A co-leader can ask to take over Raven. BARON is emailed; with no answer in 72
/// hours, the co-leader becomes owner." The clock is injected, so these do not wait three days.</para>
/// </summary>
public class TakeoverTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Person _coLeader = null!;
    private Guid _planId;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync(confirmOwner: true);
        _coLeader = await _f.NewCoLeaderAsync(_planId);
        await _f.ConfirmEmailAsync(_coLeader.Client, _coLeader.Email);
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private Task<HttpResponseMessage> AskAsync() =>
        _coLeader.Client.PostAsync($"api/plans/{_planId}/staff/takeover", null);

    private Task<JsonElement> ViewAsync(Person who) =>
        who.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/staff/takeover")!;

    private Task<StaffRole> RoleOfAsync(Guid accountId) => _f.DbAsync(async db =>
        (await db.FactionStaff.AsNoTracking()
            .FirstAsync(s => s.FactionPlanId == _planId && s.AccountId == accountId)).Role);

    [Fact]
    public async Task Asking_does_not_move_the_side()
    {
        // Asking is not taking. The owner has three days.
        (await AskAsync()).StatusCode.Should().Be(HttpStatusCode.OK);

        (await RoleOfAsync(_owner.Id)).Should().Be(StaffRole.Owner);
        (await RoleOfAsync(_coLeader.Id)).Should().Be(StaffRole.CoLeader);

        JsonElement view = await ViewAsync(_owner);
        view.GetProperty("isOpen").GetBoolean().Should().BeTrue();
        view.GetProperty("autoApproveAt").GetDateTimeOffset()
            .Should().Be(_f.Clock.GetUtcNow() + TakeoverRequest.Window);
    }

    [Fact]
    public async Task The_owner_is_emailed_because_that_email_is_the_protection()
    {
        /* Three days of silence hands the side over. If the email does not arrive, the owner loses
         * their side without ever being asked. */
        await AskAsync();

        /* The queue is in-process and the worker sends on its own thread, so this waits rather
         * than asserting on a race. A missing email here is a real failure, not a slow one. */
        await _f.Email.WaitForAsync(m => m.To == _owner.Email && m.Subject.Contains("take over"));
    }

    [Fact]
    public async Task The_owner_can_decline_inside_the_window()
    {
        await AskAsync();
        _f.Clock.Advance(TimeSpan.FromHours(71));

        HttpResponseMessage res = await _owner.Client.PostAsync(
            $"api/plans/{_planId}/staff/takeover/decline", null);
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        // And the clock running out afterwards changes nothing: a no is a no.
        _f.Clock.Advance(TimeSpan.FromHours(100));
        await ViewAsync(_owner);

        (await RoleOfAsync(_owner.Id)).Should().Be(StaffRole.Owner, "declining ends it");
        (await RoleOfAsync(_coLeader.Id)).Should().Be(StaffRole.CoLeader);
    }

    [Fact]
    public async Task Nothing_happens_one_minute_before_the_window_closes()
    {
        // The boundary from the safe side, so an off-by-one shows up.
        await AskAsync();
        _f.Clock.Advance(TakeoverRequest.Window - TimeSpan.FromMinutes(1));
        await ViewAsync(_coLeader);

        (await RoleOfAsync(_owner.Id)).Should().Be(StaffRole.Owner);
    }

    [Fact]
    public async Task After_72_hours_of_silence_the_co_leader_becomes_the_leader()
    {
        await AskAsync();
        _f.Clock.Advance(TakeoverRequest.Window);
        await ViewAsync(_coLeader);

        (await RoleOfAsync(_coLeader.Id)).Should().Be(StaffRole.Owner, "silence hands it over");
        (await RoleOfAsync(_owner.Id)).Should().Be(StaffRole.CoLeader,
            "the old leader stays on the side, as S03 draws it");

        int owners = await _f.DbAsync(async db => await db.FactionStaff
            .CountAsync(s => s.FactionPlanId == _planId && s.Role == StaffRole.Owner));
        owners.Should().Be(1, "a plan has exactly one owner");
    }

    [Fact]
    public async Task The_transfer_is_written_to_the_audit_trail()
    {
        await AskAsync();
        _f.Clock.Advance(TakeoverRequest.Window);
        await ViewAsync(_coLeader);

        var actions = await _f.DbAsync(async db => await db.PlanActivities.AsNoTracking()
            .Where(a => a.FactionPlanId == _planId)
            .Select(a => a.Action).ToListAsync());

        actions.Should().Contain("staff.takeoverRequested");
        actions.Should().Contain("staff.takeoverCompleted", "a side changing hands is the entry that matters");
    }

    [Fact]
    public async Task A_co_leader_removed_while_the_clock_ran_does_not_get_the_side()
    {
        /* Handing a side to somebody who no longer leads it would be worse than doing nothing. */
        await AskAsync();
        (await _owner.Client.DeleteAsync($"api/plans/{_planId}/staff/{_coLeader.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        _f.Clock.Advance(TakeoverRequest.Window);
        await ViewAsync(_owner);

        (await RoleOfAsync(_owner.Id)).Should().Be(StaffRole.Owner);
    }

    [Fact]
    public async Task Two_co_leaders_cannot_both_have_a_request_running()
    {
        // Otherwise they race, and whichever settled last would win by accident.
        await AskAsync();

        Person other = await _f.NewCoLeaderAsync(_planId);
        await _f.ConfirmEmailAsync(other.Client, other.Email);

        HttpResponseMessage res = await other.Client.PostAsync($"api/plans/{_planId}/staff/takeover", null);
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.Content.ReadAsStringAsync()).Should().Contain("alreadyAsked");
    }

    [Fact]
    public async Task The_owner_cannot_ask_to_take_over_their_own_side()
    {
        HttpResponseMessage res = await _owner.Client.PostAsync($"api/plans/{_planId}/staff/takeover", null);
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.Content.ReadAsStringAsync()).Should().Contain("alreadyOwner");
    }

    [Fact]
    public async Task A_player_cannot_ask_at_all()
    {
        (Person player, _) = await _f.NewPlayerAsync(_planId, name: "Player");
        HttpResponseMessage res = await player.Client.PostAsync($"api/plans/{_planId}/staff/takeover", null);
        res.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_co_leader_can_withdraw_before_it_is_decided()
    {
        await AskAsync();
        (await _coLeader.Client.DeleteAsync($"api/plans/{_planId}/staff/takeover"))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        _f.Clock.Advance(TakeoverRequest.Window + TimeSpan.FromHours(1));
        await ViewAsync(_owner);

        (await RoleOfAsync(_owner.Id)).Should().Be(StaffRole.Owner, "they changed their mind");
    }
}
