using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.ChangeRequests;

/// <summary>
/// Roster change requests (RCHG-01..05): a player asks about their own row only; staff decide; nothing
/// crosses plans, including the squad an approval moves the player into.
/// </summary>
public class RosterChangeRequestTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;
    private Person _viper = null!;
    private Guid _viperRow;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync();
        (_viper, _viperRow) = await _f.NewPlayerAsync(_planId, "Dana Ruiz", "VIPER");
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private string P(string path = "", Guid? planId = null) => $"api/plans/{planId ?? _planId}/change-requests{path}";

    private async Task<Guid> SubmitAsync(HttpClient c, string note = "Move me to 1-2 Dagger with my friends")
    {
        HttpResponseMessage res = await c.PostAsJsonAsync(P(), new { note });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await res.JsonAsync()).GetProperty("id").GetGuid();
    }

    // ── The player's side ────────────────────────────────────────────────────

    [Fact]
    public async Task A_player_submits_sees_and_cancels_their_own_request()
    {
        (await _viper.Client.GetAsync(P("/mine"))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        Guid id = await SubmitAsync(_viper.Client);

        JsonElement mine = await _viper.Client.GetFromJsonAsync<JsonElement>(P("/mine"));
        mine.GetProperty("id").GetGuid().Should().Be(id);
        mine.GetProperty("status").GetString().Should().Be("Pending");

        HttpResponseMessage again = await _viper.Client.PostAsJsonAsync(P(), new { note = "again" });
        again.StatusCode.Should().Be(HttpStatusCode.Conflict);

        (await _viper.Client.DeleteAsync(P($"/{id}"))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _viper.Client.GetAsync(P("/mine"))).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task A_player_cannot_see_or_cancel_someone_elses_request()
    {
        Guid viperRequest = await SubmitAsync(_viper.Client);
        (Person kai, _) = await _f.NewPlayerAsync(_planId, "Kai Lund");

        (await kai.Client.GetAsync(P("/mine"))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await kai.Client.DeleteAsync(P($"/{viperRequest}"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await kai.Client.GetAsync(P())).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _f.DbAsync(db => db.RosterChangeRequests.AnyAsync(r => r.Id == viperRequest))).Should().BeTrue();
    }

    [Fact]
    public async Task Staff_without_a_roster_row_and_strangers_cannot_submit()
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(P(), new { note = "x" });
        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await res.ReasonAsync()).Should().Be("notOnRoster");

        Person stranger = await _f.PersonAsync();
        (await stranger.Client.PostAsJsonAsync(P(), new { note = "x" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.Client.GetAsync(P("/mine"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ── The staff side ───────────────────────────────────────────────────────

    [Fact]
    public async Task Staff_list_pending_and_approve_which_moves_the_player_and_emails_them()
    {
        (Guid platoonId, Guid squadId) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-2 Dagger");
        Guid id = await SubmitAsync(_viper.Client);
        Person atlas = await _f.NewCoLeaderAsync(_planId);

        JsonElement pending = await atlas.Client.GetFromJsonAsync<JsonElement>(P());
        pending.EnumerateArray().Should().ContainSingle();
        pending[0].GetProperty("player").GetProperty("name").GetString().Should().Be("Dana Ruiz");

        (await atlas.Client.PostAsJsonAsync(P($"/{id}/approve"), new { platoonId, squadId, commanderNote = "Approved <b>after</b> review" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        EventPlayer row = await _f.RowAsync(_viperRow);
        row.SquadId.Should().Be(squadId);
        row.PlatoonId.Should().Be(platoonId);
        var request = await _f.DbAsync(db => db.RosterChangeRequests.SingleAsync(r => r.Id == id));
        request.Status.Should().Be(RosterChangeStatus.Approved);

        var mail = await _f.Email.WaitForAsync(m => m.To == _viper.Email && m.Subject.Contains("approved"));
        mail.Text.Should().Contain("Dana Ruiz").And.Contain("Move me to 1-2 Dagger").And.Contain("Approved <b>after</b> review");
        mail.Html.Should().Contain("Approved &lt;b&gt;after&lt;/b&gt; review");

        HttpResponseMessage twice = await atlas.Client.PostAsJsonAsync(P($"/{id}/approve"), new { platoonId, squadId });
        twice.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await _f.DbAsync(db => db.PlanActivities.AnyAsync(a => a.FactionPlanId == _planId && a.Action == "changeRequest.approved"))).Should().BeTrue();
    }

    [Fact]
    public async Task Deny_resolves_and_emails_the_player()
    {
        Guid id = await SubmitAsync(_viper.Client);
        (await _owner.Client.PostAsJsonAsync(P($"/{id}/deny"), new { commanderNote = "Squads are full" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var mail = await _f.Email.WaitForAsync(m => m.To == _viper.Email && m.Subject.Contains("denied"));
        mail.Text.Should().Contain("Squads are full");
        (await _viper.Client.GetFromJsonAsync<JsonElement>(P("/mine"))).GetProperty("status").GetString().Should().Be("Denied");
    }

    [Fact]
    public async Task Players_cannot_decide()
    {
        Guid id = await SubmitAsync(_viper.Client);
        (Guid platoonId, Guid squadId) = await _f.AddUnitsAsync(_planId);
        (await _viper.Client.PostAsJsonAsync(P($"/{id}/approve"), new { platoonId, squadId })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _viper.Client.PostAsJsonAsync(P($"/{id}/deny"), new { })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _viper.Client.PostAsJsonAsync($"api/plans/{_planId}/change-decisions",
            new { eventPlayerId = _viperRow, decision = "approved", requestedChangeSummary = "x" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Approve_refuses_a_squad_of_another_plan_or_another_platoon()
    {
        Guid id = await SubmitAsync(_viper.Client);
        (Guid platoonA, Guid squadA) = await _f.AddUnitsAsync(_planId, "A Platoon", "A Squad");
        (Guid platoonA2, _) = await _f.AddUnitsAsync(_planId, "A2 Platoon", "A2 Squad");
        HttpResponseMessage created = await _owner.Client.PostAsJsonAsync("api/plans", new { eventName = "OP: COLD STEEL", sideName = "Raven" });
        Guid planB = (await created.JsonAsync()).GetProperty("id").GetGuid();
        (Guid platoonB, Guid squadB) = await _f.AddUnitsAsync(planB, "B Platoon", "B Squad");

        // The old approve checked squad-in-platoon only, so another event's platoon+squad pair passed.
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(P($"/{id}/approve"), new { platoonId = platoonB, squadId = squadB });
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.ReasonAsync()).Should().Be("squadNotInPlatoon");
        (await _owner.Client.PostAsJsonAsync(P($"/{id}/approve"), new { platoonId = platoonA2, squadId = squadA })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        EventPlayer row = await _f.RowAsync(_viperRow);
        row.SquadId.Should().BeNull();
        (await _f.DbAsync(db => db.RosterChangeRequests.SingleAsync(r => r.Id == id))).Status.Should().Be(RosterChangeStatus.Pending);
        platoonA.Should().NotBeEmpty();
    }

    [Fact]
    public async Task No_route_reaches_a_request_or_player_of_another_plan()
    {
        (Person otherOwner, Guid planB) = await _f.NewPlanAsync("Viper Company");
        (Person playerB, Guid rowB) = await _f.NewPlayerAsync(planB, "B Player");
        Guid requestB = (await (await playerB.Client.PostAsJsonAsync(P(planId: planB), new { note = "x" })).JsonAsync()).GetProperty("id").GetGuid();
        (Guid platoonA, Guid squadA) = await _f.AddUnitsAsync(_planId);

        async Task NotFound(Task<HttpResponseMessage> call) => (await call).StatusCode.Should().Be(HttpStatusCode.NotFound);
        await NotFound(_owner.Client.PostAsJsonAsync(P($"/{requestB}/approve"), new { platoonId = platoonA, squadId = squadA }));
        await NotFound(_owner.Client.PostAsJsonAsync(P($"/{requestB}/deny"), new { }));
        await NotFound(_owner.Client.PostAsJsonAsync($"api/plans/{_planId}/change-decisions",
            new { eventPlayerId = rowB, decision = "approved", requestedChangeSummary = "x" }));
        (await _owner.Client.GetFromJsonAsync<JsonElement>(P())).GetArrayLength().Should().Be(0);

        (await _f.RowAsync(rowB)).SquadId.Should().BeNull();
        (await _f.DbAsync(db => db.RosterChangeRequests.SingleAsync(r => r.Id == requestB))).Status.Should().Be(RosterChangeStatus.Pending);
        otherOwner.Id.Should().NotBe(_owner.Id);
    }

    // ── Decision emails sent by hand ─────────────────────────────────────────

    [Fact]
    public async Task Staff_queue_a_decision_email_for_a_bound_player_only()
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/change-decisions",
            new { eventPlayerId = _viperRow, decision = "denied", requestedChangeSummary = "Stay in current assignment" });
        res.StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await res.JsonAsync()).GetProperty("queued").GetBoolean().Should().BeTrue();
        var mail = await _f.Email.WaitForAsync(m => m.To == _viper.Email && m.Subject.Contains("denied"));
        mail.Text.Should().Contain("Stay in current assignment");

        Guid unbound = await _f.AddRosterRowAsync(_planId, "pasted@test.com", "Pasted");
        res = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/change-decisions",
            new { eventPlayerId = unbound, decision = "approved", requestedChangeSummary = "x" });
        res.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        res = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/change-decisions",
            new { eventPlayerId = _viperRow, decision = "maybe", requestedChangeSummary = "x" });
        (await res.ReasonAsync()).Should().Be("badDecision");
    }
}
