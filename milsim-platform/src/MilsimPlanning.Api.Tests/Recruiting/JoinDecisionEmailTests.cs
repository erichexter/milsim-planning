using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Recruiting;

/// <summary>
/// #1232, findings M9 and M10 of the M1a review.
///
/// <para>M9: the join screens say "we email you". These tests check that approve, offer and decline
/// each send that email, and that nobody else gets one.</para>
/// <para>M10: the link close time follows the event dates, unless the leader set it by hand.</para>
/// </summary>
public class JoinDecisionEmailTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    private async Task<string> OpenLinkAsync() =>
        (await (await _owner.Client.PostAsync($"api/plans/{_planId}/recruiting/link", null))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("slug").GetString()!;

    private Task SettingsAsync(object body) =>
        _owner.Client.PatchAsJsonAsync($"api/plans/{_planId}/recruiting/settings", body);

    private async Task<Person> JoinedAsync(string slug, string name)
    {
        Person p = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(p.Client, p.Email);
        (await p.Client.PostAsJsonAsync($"api/join/{slug}", new { name })).EnsureSuccessStatusCode();
        return p;
    }

    private Task<EventPlayer> RowAsync(string email) => _f.DbAsync(async db =>
        await db.EventPlayers.AsNoTracking().FirstAsync(p => p.FactionPlanId == _planId && p.Email == email));

    private Task SetDatesAsync(string starts, string ends) =>
        _owner.Client.PutAsJsonAsync($"api/plans/{_planId}",
            new { eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven", startsOn = starts, endsOn = ends })
            .ContinueWith(t => t.Result.EnsureSuccessStatusCode());

    private Task<FactionPlan> PlanAsync() => _f.DbAsync(async db =>
        await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == _planId));

    // ── M9 ────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Approving_a_joiner_emails_that_person_and_nobody_else()
    {
        string slug = await OpenLinkAsync();
        Person sam = await JoinedAsync(slug, "Sam Reed");
        Person other = await JoinedAsync(slug, "Other Person");

        // Control: joining alone sends no decision email.
        _f.Email.Sent.Should().NotContain(m => m.To == sam.Email && m.Subject.StartsWith("You are on"));

        EventPlayer row = await RowAsync(sam.Email);
        (await _owner.Client.PostAsync($"api/plans/{_planId}/recruiting/approvals/{row.Id}", null)).EnsureSuccessStatusCode();

        await _f.Email.WaitForAsync(m => m.To == sam.Email && m.Subject.StartsWith("You are on"));
        _f.Email.Sent.Should().NotContain(m => m.To == other.Email && m.Subject.StartsWith("You are on"),
            "somebody still waiting must not be told they are in");
    }

    [Fact]
    public async Task Declining_a_joiner_emails_that_person()
    {
        string slug = await OpenLinkAsync();
        Person sam = await JoinedAsync(slug, "Sam Reed");
        Person other = await JoinedAsync(slug, "Other Person");

        EventPlayer row = await RowAsync(sam.Email);
        (await _owner.Client.DeleteAsync($"api/plans/{_planId}/recruiting/approvals/{row.Id}")).EnsureSuccessStatusCode();

        await _f.Email.WaitForAsync(m => m.To == sam.Email && m.Subject.StartsWith("Your request to join"));
        _f.Email.Sent.Should().NotContain(m => m.To == other.Email && m.Subject.StartsWith("Your request to join"));
    }

    [Fact]
    public async Task A_place_that_opens_emails_the_person_who_is_offered_it_once()
    {
        await SettingsAsync(new { cap = 1, approveOffListJoins = false });
        string slug = await OpenLinkAsync();
        Person first = await JoinedAsync(slug, "First");
        Person waiting = await JoinedAsync(slug, "Waiting");

        await _f.DbAsync(async db =>
        {
            (await db.EventPlayers.FirstAsync(p => p.FactionPlanId == _planId && p.Email == first.Email))
                .Status = RosterStatus.Lapsed;
            return await db.SaveChangesAsync();
        });

        // Reading the page settles offers. Read it three times: the person is still told only once.
        for (int i = 0; i < 3; i++)
            await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/recruiting");

        await _f.Email.WaitForAsync(m => m.To == waiting.Email && m.Subject.StartsWith("A place opened"));
        await Task.Delay(300);
        _f.Email.Sent.Count(m => m.To == waiting.Email && m.Subject.StartsWith("A place opened")).Should().Be(1);
        _f.Email.Sent.Should().NotContain(m => m.To == first.Email && m.Subject.StartsWith("A place opened"));
    }

    // ── M10 ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_close_time_follows_the_event_when_it_moves()
    {
        await SetDatesAsync("2026-12-20", "2026-12-21");
        await OpenLinkAsync();
        (await PlanAsync()).JoinLinkClosesAt.Should().Be(new DateTimeOffset(2026, 12, 18, 23, 59, 0, TimeSpan.Zero));

        await SetDatesAsync("2026-12-27", "2026-12-28");
        (await PlanAsync()).JoinLinkClosesAt.Should().Be(new DateTimeOffset(2026, 12, 25, 23, 59, 0, TimeSpan.Zero),
            "a leader who moves the event a week must not find the link closed on the old date");

        JsonElement view = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/recruiting");
        view.GetProperty("closesFollowsEvent").GetBoolean().Should().BeTrue("the page says the date follows the event");
    }

    [Fact]
    public async Task A_link_opened_before_the_dates_gets_a_close_time_when_they_are_typed()
    {
        await OpenLinkAsync();
        (await PlanAsync()).JoinLinkClosesAt.Should().BeNull();

        await SetDatesAsync("2026-12-20", "2026-12-21");
        (await PlanAsync()).JoinLinkClosesAt.Should().Be(new DateTimeOffset(2026, 12, 18, 23, 59, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task A_close_time_set_by_hand_is_left_alone()
    {
        await SetDatesAsync("2026-12-20", "2026-12-21");
        await OpenLinkAsync();
        DateTimeOffset byHand = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
        await _f.DbAsync(async db =>
        {
            (await db.FactionPlans.FirstAsync(p => p.Id == _planId)).JoinLinkClosesAt = byHand;
            return await db.SaveChangesAsync();
        });

        await SetDatesAsync("2026-12-27", "2026-12-28");
        (await PlanAsync()).JoinLinkClosesAt.Should().Be(byHand, "the leader chose that time; the event does not own it");
        (await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/recruiting"))
            .GetProperty("closesFollowsEvent").GetBoolean().Should().BeFalse();
    }
}
