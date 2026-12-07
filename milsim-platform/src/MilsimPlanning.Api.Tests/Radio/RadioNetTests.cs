using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Radio;

/// <summary>Radio nets through the API (CM2, #1032): legal channels only, conflicts, the marshal net, who sees what, CHIRP.</summary>
public class RadioNetTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync();
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private string P => $"api/plans/{_planId}/radio";

    private async Task<JsonElement> AddAsync(object net)
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync($"{P}/nets", net);
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        return await res.JsonAsync();
    }

    private static JsonElement NetNamed(JsonElement view, string name) =>
        view.GetProperty("nets").EnumerateArray().Single(n => n.GetProperty("name").GetString() == name);

    [Fact]
    public async Task Only_a_channel_from_the_regions_list_is_saved()
    {
        foreach ((object body, string reason) in new (object, string)[]
                 {
                     (new { name = "Hammer", primaryChannel = "PMR1" }, "channelNotInRegion"),
                     (new { name = "Hammer", primaryChannel = "FRS99" }, "channelNotInRegion"),
                     (new { name = "Hammer", primaryChannel = "462.5625" }, "channelNotInRegion"),
                     (new { name = "Hammer", primaryChannel = "FRS1", alternateChannel = "PMR2" }, "channelNotInRegion"),
                     (new { name = "Hammer", primaryChannel = "FRS3", alternateChannel = "GMRS3" }, "alternateSameAsPrimary"),
                     (new { name = " ", primaryChannel = "FRS1" }, "nameBlank"),
                 })
        {
            HttpResponseMessage res = await _owner.Client.PostAsJsonAsync($"{P}/nets", body);
            res.StatusCode.Should().Be(HttpStatusCode.BadRequest, body.ToString());
            (await res.ReasonAsync()).Should().Be(reason, body.ToString());
        }
        (await _f.DbAsync(db => db.RadioNets.CountAsync(n => n.FactionPlanId == _planId))).Should().Be(0);

        // The page's list is the region's list and nothing else.
        JsonElement view = await AddAsync(new { name = "Hammer", primaryChannel = "frs1", alternateChannel = "FRS2" });
        view.GetProperty("channels").GetArrayLength().Should().Be(49);
        NetNamed(view, "Hammer").GetProperty("primary").GetProperty("id").GetString().Should().Be("FRS1");
    }

    [Fact]
    public async Task Two_nets_on_one_frequency_are_shown_as_a_conflict()
    {
        await AddAsync(new { name = "Hammer", primaryChannel = "FRS1", alternateChannel = "FRS2" });
        await AddAsync(new { name = "Anvil", primaryChannel = "FRS3", alternateChannel = "FRS4" });
        JsonElement view = await AddAsync(new { name = "Spear", primaryChannel = "GMRS3", alternateChannel = "FRS6" });

        JsonElement conflict = view.GetProperty("conflicts").EnumerateArray().Single();
        conflict.GetProperty("channelLabel").GetString().Should().Be("FRS 3 / GMRS 3");
        conflict.GetProperty("nets").EnumerateArray().Select(n => n.GetString()).Should().BeEquivalentTo("Anvil", "Spear");
        NetNamed(view, "Anvil").GetProperty("check").GetString().Should().Be("conflict");
        NetNamed(view, "Spear").GetProperty("check").GetString().Should().Be("conflict");
        NetNamed(view, "Hammer").GetProperty("check").GetString().Should().Be("ok");

        // Moving one of them clears it, and the change log says what moved.
        Guid spear = NetNamed(view, "Spear").GetProperty("id").GetGuid();
        HttpResponseMessage moved = await _owner.Client.PutAsJsonAsync($"{P}/nets/{spear}", new { name = "Spear", primaryChannel = "FRS5", alternateChannel = "FRS6" });
        JsonElement after = await moved.JsonAsync();
        after.GetProperty("conflicts").GetArrayLength().Should().Be(0);
        after.GetProperty("log").EnumerateArray().Select(l => l.GetProperty("text").GetString())
            .Should().Contain("Spear primary GMRS 3 -> FRS 5");
    }

    [Fact]
    public async Task The_events_marshal_net_is_kept_clear()
    {
        await AddAsync(new { name = "Hammer", primaryChannel = "MURS1" });
        HttpResponseMessage set = await _owner.Client.PutAsJsonAsync($"{P}/settings", new { region = "US", marshalChannel = "MURS1" });
        JsonElement view = await set.JsonAsync();
        view.GetProperty("marshal").GetProperty("label").GetString().Should().Be("MURS 1");
        view.GetProperty("conflicts").EnumerateArray().Single().GetProperty("marshal").GetBoolean().Should().BeTrue();
        NetNamed(view, "Hammer").GetProperty("check").GetString().Should().Be("conflict");

        HttpResponseMessage bad = await _owner.Client.PutAsJsonAsync($"{P}/settings", new { region = "US", marshalChannel = "PMR1" });
        (await bad.ReasonAsync()).Should().Be("channelNotInRegion");
    }

    [Fact]
    public async Task The_region_cannot_change_under_nets_that_would_become_illegal()
    {
        JsonElement view = await AddAsync(new { name = "Hammer", primaryChannel = "FRS1" });
        HttpResponseMessage refused = await _owner.Client.PutAsJsonAsync($"{P}/settings", new { region = "EU" });
        refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await refused.ReasonAsync()).Should().Be("netsOutsideRegion");

        Guid hammer = NetNamed(view, "Hammer").GetProperty("id").GetGuid();
        (await _owner.Client.DeleteAsync($"{P}/nets/{hammer}")).StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement eu = await (await _owner.Client.PutAsJsonAsync($"{P}/settings", new { region = "EU" })).JsonAsync();
        eu.GetProperty("region").GetProperty("id").GetString().Should().Be("EU");
        eu.GetProperty("channels").EnumerateArray().Should().OnlyContain(c => c.GetProperty("id").GetString()!.StartsWith("PMR"));
        (await _owner.Client.PostAsJsonAsync($"{P}/nets", new { name = "Hammer", primaryChannel = "FRS1" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await _owner.Client.PostAsJsonAsync($"{P}/nets", new { name = "Hammer", primaryChannel = "PMR1" })).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>
    /// Players see the side's nets and their own unit's; leaders see them all; only staff edit and
    /// read the change log. Each reader's list is compared whole, so an empty list cannot pass.
    /// </summary>
    [Fact]
    public async Task Each_reader_sees_their_own_nets_and_only_staff_edit()
    {
        (Guid platoon1, Guid squad11) = await _f.AddUnitsAsync(_planId, "1st Platoon", "1-1 Viper");
        (Guid platoon2, Guid squad21) = await _f.AddUnitsAsync(_planId, "2nd Platoon", "2-1 Mako");
        await AddAsync(new { name = "Command", primaryChannel = "GMRS20" });
        await AddAsync(new { name = "Hammer", platoonId = platoon1, primaryChannel = "FRS1" });
        await AddAsync(new { name = "Viper", squadId = squad11, primaryChannel = "FRS8" });
        await AddAsync(new { name = "Anvil", platoonId = platoon2, primaryChannel = "FRS3" });
        await AddAsync(new { name = "Mako", squadId = squad21, primaryChannel = "FRS3" });

        (Person player, Guid row) = await _f.NewPlayerAsync(_planId, "Viper rifleman");
        (Person squadLeader, _) = await _f.NewPlayerAsync(_planId, "Mako lead", unit: UnitRole.SquadLeader);
        await _f.DbAsync(db => db.EventPlayers.Where(p => p.Id == row).ExecuteUpdateAsync(x => x.SetProperty(p => p.SquadId, squad11)));
        Person stranger = await _f.PersonAsync();

        static string[] Names(JsonElement v) => v.GetProperty("nets").EnumerateArray().Select(n => n.GetProperty("name").GetString()!).ToArray();

        JsonElement mine = await player.Client.GetFromJsonAsync<JsonElement>(P);
        Names(mine).Should().BeEquivalentTo("Command", "Hammer", "Viper");
        mine.GetProperty("conflicts").GetArrayLength().Should().Be(0, "the conflicts name other units' nets");
        mine.GetProperty("canEdit").GetBoolean().Should().BeFalse();
        mine.GetProperty("log").GetArrayLength().Should().Be(0);

        JsonElement lead = await squadLeader.Client.GetFromJsonAsync<JsonElement>(P);
        Names(lead).Should().BeEquivalentTo("Command", "Hammer", "Viper", "Anvil", "Mako");
        lead.GetProperty("conflicts").GetArrayLength().Should().Be(1);

        JsonElement staff = await _owner.Client.GetFromJsonAsync<JsonElement>(P);
        staff.GetProperty("canEdit").GetBoolean().Should().BeTrue();
        staff.GetProperty("log").GetArrayLength().Should().Be(5);
        staff.GetProperty("units").GetArrayLength().Should().Be(4);

        (await player.Client.PostAsJsonAsync($"{P}/nets", new { name = "Mine", primaryChannel = "FRS9" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await squadLeader.Client.PutAsJsonAsync($"{P}/settings", new { region = "US", marshalChannel = "MURS1" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await stranger.Client.GetAsync(P)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.Client.GetAsync($"{P}/chirp.csv")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // The CHIRP file holds what the reader can see, and nothing else.
        HttpResponseMessage csv = await player.Client.GetAsync($"{P}/chirp.csv");
        csv.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        string text = await csv.Content.ReadAsStringAsync();
        text.Should().StartWith("Location,Name,Frequency,").And.Contain("HAMMER").And.Contain("VIPER").And.NotContain("ANVIL").And.NotContain("MAKO");
    }

    [Fact]
    public async Task A_unit_from_another_plan_is_refused()
    {
        (_, Guid otherPlan) = await _f.NewPlanAsync();
        (Guid otherPlatoon, Guid otherSquad) = await _f.AddUnitsAsync(otherPlan);
        HttpResponseMessage p = await _owner.Client.PostAsJsonAsync($"{P}/nets", new { name = "X", platoonId = otherPlatoon, primaryChannel = "FRS1" });
        p.StatusCode.Should().Be(HttpStatusCode.NotFound);
        HttpResponseMessage s = await _owner.Client.PostAsJsonAsync($"{P}/nets", new { name = "X", squadId = otherSquad, primaryChannel = "FRS1" });
        s.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
