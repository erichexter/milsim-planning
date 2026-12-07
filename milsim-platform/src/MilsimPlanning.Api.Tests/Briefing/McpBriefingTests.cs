using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;
using MilsimPlanning.Api.Tests.Plans;

namespace MilsimPlanning.Api.Tests.Briefing;

/// <summary>
/// The MCP tools <c>get_briefing</c> and <c>write_briefing_section</c> (#1026, shipped with the Briefing
/// editor #1023) through /plan/mcp with an assistant's token. They call the same ContentService as the web
/// editor, so these tests prove the assistant gets the same rules: raw HTML stripped, the section lock
/// respected, a co-leaders-only section never sent to Tracking, and a draft that players do not see.
/// </summary>
public class McpBriefingTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;
    private HttpClient _bot = null!;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync();
        _bot = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Claude", scope: "write"));
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private Task<(JsonElement Answer, bool IsError)> ToolAsync(string tool, object args, HttpClient? c = null) =>
        McpCreatePlanTests.CallAsync(c ?? _bot, tool, args);

    private Task<JsonElement> WebListAsync(HttpClient c) => c.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/info-sections");

    private Task<int> SectionCountAsync() => _f.DbAsync(db => db.InfoSections.CountAsync(s => s.FactionPlanId == _planId));

    [Fact]
    public async Task The_tools_are_registered_with_schemas_and_descriptions_that_say_what_they_do()
    {
        (_, JsonElement list, _) = await McpTests.RpcAsync(_bot, "tools/list");
        var tools = list.GetProperty("result").GetProperty("tools").EnumerateArray().ToDictionary(t => t.GetProperty("name").GetString()!);

        tools.Should().ContainKeys("get_briefing", "write_briefing_section");
        string description = tools["write_briefing_section"].GetProperty("description").GetString()!;
        description.Should().Contain("REPLACES").And.Contain("Raw HTML is stripped").And.Contain("DRAFT").And.Contain("sectionLocked");

        JsonElement schema = tools["write_briefing_section"].GetProperty("inputSchema");
        schema.GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .Should().Contain(["planId", "title", "bodyMarkdown", "sectionId", "audience", "inTracking", "publish"]);
        schema.GetProperty("required").EnumerateArray().Select(r => r.GetString())
            .Should().BeEquivalentTo("planId", "title", "bodyMarkdown");
    }

    [Fact]
    public async Task A_section_is_saved_as_a_draft_and_the_same_call_twice_does_not_make_two()
    {
        (JsonElement first, bool err1) = await ToolAsync("write_briefing_section", new { planId = _planId, title = "Mission (OPORD)", bodyMarkdown = "Hold the ridge." });
        err1.Should().BeFalse(first.ToString());
        first.GetProperty("publishedAt").ValueKind.Should().Be(JsonValueKind.Null, "a draft by default");
        first.GetProperty("audience").GetString().Should().Be("everyone");

        // The same title in other capitals is the same section.
        (JsonElement second, bool err2) = await ToolAsync("write_briefing_section", new { planId = _planId, title = "mission (opord)", bodyMarkdown = "Hold the ridge until ENDEX." });
        err2.Should().BeFalse(second.ToString());
        second.GetProperty("id").GetGuid().Should().Be(first.GetProperty("id").GetGuid());
        (await SectionCountAsync()).Should().Be(1);

        // Players read nothing until it is published.
        (Person player, _) = await _f.NewPlayerAsync(_planId);
        (await WebListAsync(player.Client)).GetArrayLength().Should().Be(0);

        (JsonElement published, _) = await ToolAsync("write_briefing_section", new { planId = _planId, title = "Mission (OPORD)", bodyMarkdown = "Hold the ridge until ENDEX.", publish = true });
        published.GetProperty("publishedAt").ValueKind.Should().Be(JsonValueKind.String);
        JsonElement seen = (await WebListAsync(player.Client))[0];
        seen.GetProperty("bodyMarkdown").GetString().Should().Be("Hold the ridge until ENDEX.");
    }

    [Fact]
    public async Task A_section_id_updates_that_section_even_when_the_title_changes()
    {
        (JsonElement made, _) = await ToolAsync("write_briefing_section", new { planId = _planId, title = "Comms", bodyMarkdown = "Net 1." });
        Guid id = made.GetProperty("id").GetGuid();

        (JsonElement renamed, bool err) = await ToolAsync("write_briefing_section", new { planId = _planId, sectionId = id, title = "Radio", bodyMarkdown = "Net 2.", audience = "leaders" });
        err.Should().BeFalse(renamed.ToString());
        renamed.GetProperty("id").GetGuid().Should().Be(id);
        renamed.GetProperty("title").GetString().Should().Be("Radio");
        renamed.GetProperty("audience").GetString().Should().Be("leaders");
        (await SectionCountAsync()).Should().Be(1);

        // An id from another plan is not found, and nothing is made.
        (Person other, Guid otherPlan) = await _f.NewPlanAsync();
        HttpClient otherBot = _f.ClientWith(_f.Tracking.ApiToken(other.Id, other.Email, name: "Claude", scope: "write"));
        (JsonElement foreign, bool foreignErr) = await ToolAsync("write_briefing_section", new { planId = otherPlan, sectionId = id, title = "Hijack", bodyMarkdown = "x" }, otherBot);
        foreignErr.Should().BeTrue();
        foreign.GetProperty("reason").GetString().Should().Be("notFound");
        (await SectionCountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Raw_html_is_stripped_before_it_is_stored()
    {
        (JsonElement answer, bool err) = await ToolAsync("write_briefing_section", new
        {
            planId = _planId,
            title = "<b>Rules</b>",
            bodyMarkdown = "<script>alert(1)</script>**No glass.** <iframe src=x></iframe>See <https://example.com/rules>.",
        });
        err.Should().BeFalse(answer.ToString());
        answer.GetProperty("title").GetString().Should().Be("Rules");
        answer.GetProperty("bodyMarkdown").GetString().Should().Be("alert(1)**No glass.** See <https://example.com/rules>.");

        // What is stored is what was returned: the strip is not only on the way out.
        (await _f.DbAsync(db => db.InfoSections.Where(s => s.FactionPlanId == _planId).Select(s => s.BodyMarkdown).SingleAsync()))
            .Should().NotContain("<script").And.NotContain("<iframe");
    }

    [Fact]
    public async Task A_section_a_person_is_editing_is_not_overwritten_and_the_tool_leaves_no_lock_behind()
    {
        Guid id = (await (await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/info-sections", new { title = "Mission", bodyMarkdown = "Human text." })).JsonAsync()).GetProperty("id").GetGuid();
        (await _owner.Client.PostAsync($"api/plans/{_planId}/info-sections/{id}/lock", null)).EnsureSuccessStatusCode();

        (JsonElement refused, bool isError) = await ToolAsync("write_briefing_section", new { planId = _planId, title = "Mission", bodyMarkdown = "Assistant text." });
        isError.Should().BeTrue();
        refused.GetProperty("reason").GetString().Should().Be("sectionLocked");
        (await _f.DbAsync(db => db.InfoSections.Where(s => s.Id == id).Select(s => s.BodyMarkdown).SingleAsync())).Should().Be("Human text.");

        // The person leaves; now the same call goes through, and it does not take the lock for itself.
        (await _owner.Client.DeleteAsync($"api/plans/{_planId}/info-sections/{id}/lock")).EnsureSuccessStatusCode();
        (JsonElement ok, bool okErr) = await ToolAsync("write_briefing_section", new { planId = _planId, title = "Mission", bodyMarkdown = "Assistant text." });
        okErr.Should().BeFalse(ok.ToString());
        (await _f.DbAsync(db => db.InfoSections.Where(s => s.Id == id).Select(s => s.LockedByAccountId).SingleAsync()))
            .Should().BeNull("an assistant must not leave a ten-minute lock on a section it wrote in a second");
    }

    [Fact]
    public async Task A_co_leaders_only_section_is_refused_for_Tracking_and_nothing_changes()
    {
        (JsonElement refused, bool isError) = await ToolAsync("write_briefing_section", new
        {
            planId = _planId, title = "Staff notes", bodyMarkdown = "x", audience = "coLeaders", inTracking = true,
        });
        isError.Should().BeTrue();
        refused.GetProperty("reason").GetString().Should().Be("coLeadersOnlyNotForTracking");
        (await SectionCountAsync()).Should().Be(0);

        // Control: leaders-only may go to Tracking.
        (JsonElement ok, bool okErr) = await ToolAsync("write_briefing_section", new
        {
            planId = _planId, title = "Leaders annex", bodyMarkdown = "x", audience = "leaders", inTracking = true,
        });
        okErr.Should().BeFalse(ok.ToString());
        ok.GetProperty("inTracking").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Get_briefing_gives_staff_the_drafts_and_a_player_only_what_is_published()
    {
        await ToolAsync("write_briefing_section", new { planId = _planId, title = "Situation", bodyMarkdown = "Public.", publish = true });
        await ToolAsync("write_briefing_section", new { planId = _planId, title = "Staff notes", bodyMarkdown = "Secret.", audience = "coLeaders", publish = true });
        await ToolAsync("write_briefing_section", new { planId = _planId, title = "Unfinished", bodyMarkdown = "Draft." });

        (JsonElement staff, bool staffErr) = await ToolAsync("get_briefing", new { planId = _planId });
        staffErr.Should().BeFalse(staff.ToString());
        staff.ToString().Should().Contain("Situation").And.Contain("Staff notes").And.Contain("Unfinished");

        (Person player, _) = await _f.NewPlayerAsync(_planId);
        HttpClient playerBot = _f.ClientWith(_f.Tracking.ApiToken(player.Id, player.Email, scope: "read"));
        (JsonElement asPlayer, bool playerErr) = await ToolAsync("get_briefing", new { planId = _planId }, playerBot);
        playerErr.Should().BeFalse(asPlayer.ToString());
        asPlayer.ToString().Should().Contain("Situation").And.NotContain("Staff notes").And.NotContain("Secret.").And.NotContain("Unfinished");
    }

    [Fact]
    public async Task A_read_token_a_player_and_a_stranger_cannot_write_and_the_owner_can_and_it_is_audited()
    {
        object args = new { planId = _planId, title = "Mission", bodyMarkdown = "x" };

        HttpClient reader = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, scope: "read"));
        (await ToolAsync("write_briefing_section", args, reader)).Answer.GetProperty("reason").GetString().Should().Be("readOnlyToken");

        (Person player, _) = await _f.NewPlayerAsync(_planId);
        HttpClient playerBot = _f.ClientWith(_f.Tracking.ApiToken(player.Id, player.Email, name: "Claude", scope: "write"));
        (await ToolAsync("write_briefing_section", args, playerBot)).Answer.GetProperty("reason").GetString().Should().Be("forbidden");

        Person stranger = await _f.PersonAsync();
        HttpClient strangerBot = _f.ClientWith(_f.Tracking.ApiToken(stranger.Id, stranger.Email, name: "Claude", scope: "write"));
        (await ToolAsync("write_briefing_section", args, strangerBot)).Answer.GetProperty("reason").GetString().Should().Be("notFound");
        (await SectionCountAsync()).Should().Be(0, "every refused call wrote nothing");

        // Control: the owner's write token does the same call, and it is audited as the assistant.
        (await ToolAsync("write_briefing_section", args)).IsError.Should().BeFalse();
        (await _f.DbAsync(db => db.McpToolCalls.AnyAsync(c => c.Tool == "write_briefing_section" && c.FactionPlanId == _planId && c.Via == "AI assistant (Claude)" && c.Ok)))
            .Should().BeTrue();
        (await _f.DbAsync(db => db.PlanActivities.AnyAsync(a => a.FactionPlanId == _planId && a.Action == "briefing.sectionCreated" && a.Via == "AI assistant (Claude)")))
            .Should().BeTrue();
    }
}
