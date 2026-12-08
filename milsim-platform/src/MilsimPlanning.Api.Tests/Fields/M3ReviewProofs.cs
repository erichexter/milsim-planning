using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;
using MilsimPlanning.Api.Tests.Send;

namespace MilsimPlanning.Api.Tests.Fields;

/// <summary>
/// Proofs for the M3 review (#1095, design/2026-12/reviews/m3-review.md). Each test fails on master today.
/// Each is skipped so CI stays green. The fixer removes <c>Skip</c> and makes the test pass.
/// </summary>
public class M3ReviewProofs(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>
{
    private const string Reason = "M3 review: fails on master until the finding is fixed";

    /// <summary>
    /// FINDING M1. Tracking's Games list (G10, airsoft-app#61) groups games by <c>planningEventId</c>. Send gives each
    /// side its own plan id (<c>SendJobExecutor.PlanningLinkAsync</c>), so the two side games of one field event
    /// never share one, and the list never groups them.
    /// </summary>
    [Fact(Skip = Reason)]
    public async Task M1_both_side_games_of_one_field_event_carry_the_same_planningEventId()
    {
        await using var f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?>
        {
            ["Send:Enabled"] = "true", ["Planning:PublicBaseUrl"] = "https://blufor.hexception.com/plan",
        });
        var game = new FakeTrackingGame();
        f.TrackingApi.Game = game;
        f.TrackingApi.On("GET meta", 200, """{"apiVersion":"1.0.4","features":["me","joinCodes.kind","events.planningLink"]}""");

        Person organizer = await f.PersonAsync();
        game.OwnerEmail = organizer.Email.ToLowerInvariant();
        Guid fieldId = (await (await organizer.Client.PostAsJsonAsync("api/fields", new { name = "Cedar Hill Airsoft" })).JsonAsync()).GetProperty("id").GetGuid();
        JsonElement made = await (await organizer.Client.PostAsJsonAsync($"api/fields/{fieldId}/events",
            new { name = "Winter Op 2027", startsOn = "2027-01-16", timeZone = "America/Chicago" })).JsonAsync();
        Guid eventId = made.GetProperty("id").GetGuid();
        foreach (Guid planId in made.GetProperty("planIds").EnumerateArray().Select(x => x.GetGuid()))
        {
            (await organizer.Client.PutAsync($"api/plans/{planId}/map/boundary", JsonContent.Create(JsonDocument.Parse(SendFixture.Square).RootElement))).EnsureSuccessStatusCode();
            (await organizer.Client.PostAsync($"api/plans/{planId}/map/tile-test", null)).EnsureSuccessStatusCode();
            await f.DbAsync(async db =>
            {
                db.EventPlayers.Add(new EventPlayer { FactionPlanId = planId, Name = "Player", Callsign = "P" + planId.ToString("N")[..4], Email = $"{Guid.NewGuid():N}@example.com" });
                return await db.SaveChangesAsync();
            });
        }
        (await organizer.Client.PostAsJsonAsync($"api/field-events/{eventId}/send", new { when = "now" })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        await SendFixture.SettleAsync(f, TimeSpan.FromSeconds(60));

        game.GameIds().Should().HaveCount(2);
        string?[] ids = game.GameIds().Select(g => game.PlanningOf(g).GetValueOrDefault("planningEventId")).ToArray();
        ids.Should().OnlyContain(i => i != null, "control: the link was sent at all");
        ids.Distinct().Should().HaveCount(1, "G10 groups by this id");
    }

    /// <summary>
    /// FINDING M2. K03 requires an emergency contact and says "Only the organizer sees this." No organizer route
    /// returns it: not the roster list, not the CSV export, not the event page.
    /// </summary>
    [Fact(Skip = Reason)]
    public async Task M2_the_organizer_can_read_the_emergency_contact_a_player_gave()
    {
        await using var f = new PlanningApiFactory(pg.ConnectionString);
        Person organizer = await f.PersonAsync();
        Guid fieldId = (await (await organizer.Client.PostAsJsonAsync("api/fields", new { name = "Cedar Hill Airsoft" })).JsonAsync()).GetProperty("id").GetGuid();
        JsonElement made = await (await organizer.Client.PostAsJsonAsync($"api/fields/{fieldId}/events",
            new { name = "Winter Op 2027", startsOn = "2099-01-16", timeZone = "America/Chicago" })).JsonAsync();
        Guid eventId = made.GetProperty("id").GetGuid();
        (await organizer.Client.PostAsync($"api/field-events/{eventId}/publish-sign-up", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        Person player = await f.PersonAsync();
        await f.ConfirmEmailAsync(player.Client, player.Email);
        HttpResponseMessage up = await player.Client.PostAsJsonAsync($"api/sign-up/{eventId}",
            new { name = "Dana Ruiz", callsign = "VIPER", team = "", playWith = (string?)null, emergencyContact = "Pat Ruiz 512-555-0100" });
        up.StatusCode.Should().Be(HttpStatusCode.OK, await up.Content.ReadAsStringAsync());
        Guid planId = (await up.JsonAsync()).GetProperty("planId").GetGuid();

        string[] reads =
        [
            await organizer.Client.GetStringAsync($"api/plans/{planId}/roster"),
            await organizer.Client.GetStringAsync($"api/plans/{planId}/roster/export.csv"),
            await organizer.Client.GetStringAsync($"api/field-events/{eventId}"),
        ];
        reads[0].Should().Contain("VIPER", "control: the roster read does return the player");
        reads.Should().Contain(r => r.Contains("512-555-0100"), "the page promised the organizer can read it");
    }
}
