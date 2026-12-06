using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Plans;

/// <summary>
/// "Copy from a past plan" (C06), ported from the old DuplicateEvent tests: units always, briefing
/// sections only when chosen and only from the source plan, never players, dates or status.
/// </summary>
public class CopyPlanTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    private async Task<Guid> SectionAsync(Guid planId, string title)
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync($"api/plans/{planId}/info-sections", new { title, bodyMarkdown = "text" });
        return (await res.JsonAsync()).GetProperty("id").GetGuid();
    }

    private async Task<JsonElement> CopyAsync(object body)
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/copy", body);
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return await res.JsonAsync();
    }

    [Fact]
    public async Task A_copy_has_the_units_but_no_players_and_starts_as_a_draft()
    {
        await _f.AddUnitsAsync(_planId, "Alpha Platoon", "Alpha-1");
        await _f.AddRosterRowAsync(_planId, "kai@test.com", "Kai Lund");
        await _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == _planId).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PlanStatus.Recruiting)));

        JsonElement copy = await CopyAsync(new { copyInfoSectionIds = Array.Empty<Guid>() });
        Guid copyId = copy.GetProperty("id").GetGuid();
        copy.GetProperty("eventName").GetString().Should().Be("OP: KESTREL RIDGE (copy)");
        copy.GetProperty("status").GetString().Should().Be("Draft");

        JsonElement units = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{copyId}/units");
        units.GetProperty("platoons").EnumerateArray().Select(p => p.GetProperty("name").GetString()).Should().Equal("Alpha Platoon");
        units.GetProperty("platoons")[0].GetProperty("squads")[0].GetProperty("name").GetString().Should().Be("Alpha-1");
        (await _f.DbAsync(db => db.EventPlayers.CountAsync(p => p.FactionPlanId == copyId))).Should().Be(0);
    }

    [Fact]
    public async Task Only_the_chosen_sections_of_the_source_plan_are_copied()
    {
        Guid keep = await SectionAsync(_planId, "Situation");
        await SectionAsync(_planId, "Leaders only");
        HttpResponseMessage other = await _owner.Client.PostAsJsonAsync("api/plans", new { eventName = "Other", sideName = "Other" });
        Guid otherSection = await SectionAsync((await other.JsonAsync()).GetProperty("id").GetGuid(), "From another plan");

        JsonElement copy = await CopyAsync(new { copyInfoSectionIds = new[] { keep, otherSection, Guid.NewGuid() } });

        JsonElement sections = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{copy.GetProperty("id").GetGuid()}/info-sections");
        sections.EnumerateArray().Select(s => s.GetProperty("title").GetString()).Should().Equal("Situation");
    }
}
