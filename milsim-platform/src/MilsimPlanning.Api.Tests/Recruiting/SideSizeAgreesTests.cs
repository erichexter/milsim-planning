using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Recruiting;

/// <summary>
/// #1008: two screens of one product must agree how many people are on the side.
///
/// <para>The Recruiting view counted every row by status, including unclaimed places, so it read
/// "16 on Raven · 4 places to claim" while the roster read 12. The four were counted twice: once
/// as somebody on the side, once as a place with nobody behind it.</para>
/// </summary>
public class SideSizeAgreesTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    private async Task AddPlaceAsync(string name) =>
        await _f.DbAsync(async db =>
        {
            db.EventPlayers.Add(new EventPlayer
            {
                FactionPlanId = _planId, Email = null, Name = name,
                /* UNIQUE PER ROW, not derived from the name. The hash has a unique index, and tests in a
                 * class share one database, so two tests that each add "Omar Haddad" collided on the
                 * second. Run alone, each passed, which is how this hid. */
                ClaimTokenHash = Guid.NewGuid().ToString("N"), ClaimTokenExpiresAt = DateTimeOffset.UtcNow.AddDays(30),
            });
            return await db.SaveChangesAsync();
        });

    [Fact]
    public async Task An_unclaimed_place_is_a_place_and_not_somebody_on_the_side()
    {
        await _f.AddRosterRowAsync(_planId, "a@example.com", "A");
        await _f.AddRosterRowAsync(_planId, "b@example.com", "B");
        await AddPlaceAsync("Omar Haddad");
        await AddPlaceAsync("Tom Reed");
        await AddPlaceAsync("Sam Patel");

        JsonElement view = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/recruiting");

        view.GetProperty("placesToClaim").GetInt32().Should().Be(3);
        view.GetProperty("onTheSide").GetInt32().Should().Be(2,
            "three names nobody has taken are not three people on the side");
    }

    [Fact]
    public async Task The_recruiting_page_and_the_roster_give_the_same_number()
    {
        /* THE ACTUAL FAULT: two screens, one side, two answers. A leader who sees "16 on Raven"
         * on one and "12 on the side" on the other stops trusting both. */
        await _f.AddRosterRowAsync(_planId, "a@example.com", "A");
        await AddPlaceAsync("Omar Haddad");
        await AddPlaceAsync("Tom Reed");

        JsonElement recruiting = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/recruiting");
        JsonElement roster = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/roster");

        int fromRecruiting = recruiting.GetProperty("onTheSide").GetInt32();
        int fromRoster = roster.GetProperty("counts").GetProperty("all").GetInt32();

        fromRecruiting.Should().Be(fromRoster, "one side has one size");
        fromRecruiting.Should().Be(1, "the control: the real player is still counted");
    }

    [Fact]
    public async Task Waiting_waitlisted_and_declined_rows_are_not_on_the_side_on_any_screen()
    {
        /* M6 (#1229): the roster counted every row with an email, so one held, one declined, one
         * waiting and one waitlisted read "4 on the side" there and "1" on recruiting. */
        await _f.AddRosterRowAsync(_planId, "held@example.com", "Held");
        foreach ((string email, RosterStatus status) in new[]
        {
            ("wait@example.com", RosterStatus.WaitingForApproval),
            ("list@example.com", RosterStatus.Waitlisted),
            ("no@example.com", RosterStatus.Lapsed),
        })
        {
            Guid id = await _f.AddRosterRowAsync(_planId, email, email);
            await _f.DbAsync(async db =>
            {
                (await db.EventPlayers.FindAsync(id))!.Status = status;
                return await db.SaveChangesAsync();
            });
        }

        JsonElement recruiting = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/recruiting");
        JsonElement roster = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/roster");
        JsonElement overview = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/overview");

        int fromRoster = roster.GetProperty("counts").GetProperty("onTheSide").GetInt32();
        fromRoster.Should().Be(recruiting.GetProperty("onTheSide").GetInt32());
        fromRoster.Should().Be(overview.GetProperty("counts").GetProperty("signedUp").GetInt32());
        fromRoster.Should().Be(1, "control: the held row is still counted");
        roster.GetProperty("counts").GetProperty("all").GetInt32().Should().Be(4,
            "the tab total still lists every row");
    }
}
