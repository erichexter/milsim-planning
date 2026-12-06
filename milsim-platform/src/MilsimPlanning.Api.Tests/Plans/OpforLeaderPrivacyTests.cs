using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Plans;

/// <summary>
/// Who may see the OPFOR leader's address (#994).
///
/// <para>It is a THIRD PARTY's personal data. That person does not use the product, never agreed to
/// anything, and is not on the roster. The privacy draft (site-factory#42) describes what a roster
/// holds about its own players; this is somebody else entirely.</para>
/// </summary>
public class OpforLeaderPrivacyTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync(confirmOwner: true);

        await _f.DbAsync(async db =>
        {
            Data.Entities.FactionPlan plan = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                .FirstAsync(db.FactionPlans, p => p.Id == _planId);
            plan.OpforLeaderEmail = "their.leader@example.com";
            return await db.SaveChangesAsync();
        });
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    [Fact]
    public async Task A_player_on_the_roster_cannot_see_it()
    {
        /* A side can have hundreds of players, and every one of them can read the plan. Handing
         * them a third party's address is not something the leader agreed to, let alone the person
         * whose address it is. */
        (Person player, _) = await _f.NewPlayerAsync(_planId, name: "Player");

        JsonElement plan = await player.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}");

        plan.GetRawText().Should().NotContain("their.leader@example.com",
            "a player must not be handed somebody else's email address");
    }

    [Fact]
    public async Task A_unit_leader_cannot_see_it_either()
    {
        (Person squadLeader, _) = await _f.NewPlayerAsync(
            _planId, name: "Squad leader", unit: Data.Entities.UnitRole.SquadLeader);

        JsonElement plan = await squadLeader.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}");
        plan.GetRawText().Should().NotContain("their.leader@example.com");
    }

    [Fact]
    public async Task The_leaders_who_typed_it_can_still_see_it()
    {
        // The control. They typed it, they may need to correct it, and S03 says co-leaders see
        // what the leader sees. Hiding it from them would be hiding their own work.
        JsonElement plan = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}");
        plan.GetProperty("opforLeaderEmail").GetString().Should().Be("their.leader@example.com");

        Person coLeader = await _f.NewCoLeaderAsync(_planId);
        await _f.ConfirmEmailAsync(coLeader.Client, coLeader.Email);
        JsonElement asCoLeader = await coLeader.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}");
        asCoLeader.GetProperty("opforLeaderEmail").GetString().Should().Be("their.leader@example.com");
    }

    [Fact]
    public async Task Nothing_in_the_API_sends_to_it()
    {
        /* Asserted as a fact about the SOURCE, because there is no way to prove a negative from
         * the outside. If somebody later wires it to the email service, this fails and they have
         * to change the privacy page in the same change. */
        string api = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "MilsimPlanning.Api"));
        Directory.Exists(api).Should().BeTrue("the source has to be readable for this check to mean anything");

        string[] files = Directory.GetFiles(api, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains("Migrations")).ToArray();
        files.Length.Should().BeGreaterThan(20, "an empty list would pass every assertion below");

        var senders = new List<string>();
        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            if (!text.Contains("OpforLeaderEmail")) continue;
            foreach (string marker in new[] { "EnqueueAsync", "SendAsync", "IEmailService", "NotificationJob" })
                if (text.Contains(marker)) senders.Add($"{Path.GetFileName(file)} mentions {marker}");
        }

        senders.Should().BeEmpty(
            "nothing may send to the OPFOR leader's address until the privacy page says it does");
    }
}
