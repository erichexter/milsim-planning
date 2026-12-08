using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Plans;

/// <summary>
/// The MCP tool <c>create_faction_plan</c> (#1017), through /plan/mcp with an AI assistant's token.
///
/// <para>The rule from BUILD-PLAN 3.3 is that the tool and the screen give the same answer for the
/// same account. So the refusals are compared with the wizard's own <c>POST /api/plans</c>, reason by
/// reason, and the plan the tool makes is read back through the web API.</para>
/// </summary>
public class McpCreatePlanTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    /// <summary>Calls the tool. Returns the parsed answer and whether MCP marked it an error.</summary>
    internal static async Task<(JsonElement Answer, bool IsError)> CallAsync(HttpClient c, string tool, object arguments)
    {
        (HttpStatusCode status, JsonElement body, _) = await McpTests.RpcAsync(c, "tools/call", new { name = tool, arguments });
        status.Should().Be(HttpStatusCode.OK);
        body.TryGetProperty("error", out _).Should().BeFalse(body.ToString());
        JsonElement result = body.GetProperty("result");
        bool isError = result.TryGetProperty("isError", out JsonElement e) && e.ValueKind == JsonValueKind.True;
        string text = result.GetProperty("content")[0].GetProperty("text").GetString()!;
        return (JsonDocument.Parse(text).RootElement.Clone(), isError);
    }

    private async Task<(Person Me, HttpClient Bot)> AssistantAsync(string scope = "write")
    {
        Person me = await _f.PersonAsync();
        return (me, _f.ClientWith(_f.Tracking.ApiToken(me.Id, me.Email, name: "Claude", scope: scope)));
    }

    private Task<int> OwnedAsync(Guid accountId) =>
        _f.DbAsync(db => db.FactionStaff.CountAsync(s => s.AccountId == accountId && s.Role == StaffRole.Owner));

    [Fact]
    public async Task The_tool_is_registered_with_an_input_schema_and_a_description()
    {
        (_, HttpClient bot) = await AssistantAsync();
        (_, JsonElement list, _) = await McpTests.RpcAsync(bot, "tools/list");
        JsonElement tool = list.GetProperty("result").GetProperty("tools").EnumerateArray()
            .Single(t => t.GetProperty("name").GetString() == "create_faction_plan");

        tool.GetProperty("description").GetString().Should().Contain("confirmToken");
        tool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean().Should().BeFalse();
        JsonElement schema = tool.GetProperty("inputSchema");
        string[] properties = schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToArray();
        properties.Should().Contain(["eventName", "sideName", "startsOn", "endsOn", "timeZone", "sideColor", "cap",
            "opforName", "opforColor", "opforSize", "gateOpensAtTime", "coLeaderEmails", "confirmToken"]);
        schema.GetProperty("required").EnumerateArray().Select(r => r.GetString()).Should().BeEquivalentTo("eventName", "sideName");
    }

    /// <summary>
    /// Same validation as the wizard: for each bad input, the tool refuses with the reason the wizard's
    /// create gives, and neither makes a plan. The cases are counted, so an empty table cannot pass.
    /// </summary>
    [Fact]
    public async Task The_tool_refuses_exactly_what_the_wizard_refuses()
    {
        (Person me, HttpClient bot) = await AssistantAsync();
        var cases = new (string Expected, Dictionary<string, object?> Args)[]
        {
            ("eventNameBlank", new() { ["eventName"] = " ", ["sideName"] = "Raven" }),
            ("sideNameBlank", new() { ["eventName"] = "OP", ["sideName"] = "" }),
            ("endsBeforeStart", new() { ["eventName"] = "OP", ["sideName"] = "Raven", ["startsOn"] = "2026-12-13", ["endsOn"] = "2026-12-12" }),
            ("endsBeforeStart", new() { ["eventName"] = "OP", ["sideName"] = "Raven", ["startsOn"] = "2026-12-12", ["endsOn"] = "2026-12-12", ["startsAtTime"] = "13:00", ["endsAtTime"] = "09:00" }),
            ("badTimeZone", new() { ["eventName"] = "OP", ["sideName"] = "Raven", ["timeZone"] = "Mars/Olympus" }),
            ("badColor", new() { ["eventName"] = "OP", ["sideName"] = "Raven", ["sideColor"] = "teal" }),
            ("badCap", new() { ["eventName"] = "OP", ["sideName"] = "Raven", ["cap"] = 0 }),
            ("badOpforColor", new() { ["eventName"] = "OP", ["sideName"] = "Raven", ["opforColor"] = "#12" }),
            ("badUrl", new() { ["eventName"] = "OP", ["sideName"] = "Raven", ["eventSiteUrl"] = "javascript:alert(1)" }),
            ("shortNameTooLong", new() { ["eventName"] = "OP", ["sideName"] = "Raven", ["shortName"] = new string('R', 33) }),
        };
        cases.Should().HaveCount(10);

        foreach ((string expected, Dictionary<string, object?> args) in cases)
        {
            HttpResponseMessage web = await me.Client.PostAsJsonAsync("api/plans", args);
            web.StatusCode.Should().Be(HttpStatusCode.BadRequest, expected);
            (await web.ReasonAsync()).Should().Be(expected);

            (JsonElement answer, bool isError) = await CallAsync(bot, "create_faction_plan", args);
            isError.Should().BeTrue(expected);
            answer.GetProperty("reason").GetString().Should().Be(expected, "the tool and the wizard must agree");
        }

        (await OwnedAsync(me.Id)).Should().Be(0, "no refused create may leave a plan behind");
    }

    [Fact]
    public async Task Without_co_leaders_the_plan_is_made_at_once_and_reads_back_the_same_on_the_screen()
    {
        (Person me, HttpClient bot) = await AssistantAsync();
        (JsonElement answer, bool isError) = await CallAsync(bot, "create_faction_plan", new
        {
            eventName = "OP: KESTREL RIDGE",
            sideName = "Task Force Raven",
            shortName = "Raven",
            startsOn = "2026-12-12",
            endsOn = "2026-12-13",
            timeZone = "America/Chicago",
            fieldName = "Kestrel Ranch",
            sideColor = "#2ec4b6",
            cap = 200,
            gateOpensAtTime = "06:30",
            opforSize = 200,
        });
        isError.Should().BeFalse(answer.ToString());
        answer.GetProperty("status").GetString().Should().Be("created");
        Guid planId = answer.GetProperty("plan").GetProperty("id").GetGuid();

        // The screen's answer for the same account: the plan as the web API returns it.
        JsonElement screen = await me.Client.GetFromJsonAsync<JsonElement>($"api/plans/{planId}");
        answer.GetProperty("plan").ToString().Should().Be(screen.ToString());
        screen.GetProperty("myRole").GetString().Should().Be("owner");
        screen.GetProperty("sideColor").GetString().Should().Be("#2EC4B6");

        // And it is on My plans, under the sides this account leads.
        JsonElement mine = await me.Client.GetFromJsonAsync<JsonElement>("api/plans");
        mine.GetProperty("lead").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).Should().Contain(planId);

        // The change is in the activity, via the assistant, and the call is on the plan's audit.
        JsonElement[] activity = (await me.Client.GetFromJsonAsync<JsonElement>($"api/plans/{planId}/activity")).EnumerateArray().ToArray();
        activity.Should().Contain(e => e.GetProperty("action").GetString() == "plan.created" && e.GetProperty("via").GetString() == "AI assistant (Claude)");
        activity.Should().Contain(e => e.GetProperty("action").GetString() == "create_faction_plan" && e.GetProperty("kind").GetString() == "assistantCall");
    }

    [Fact]
    public async Task Co_leader_invitations_wait_for_the_confirm_and_happen_once()
    {
        (Person me, HttpClient bot) = await AssistantAsync();
        var args = new Dictionary<string, object?>
        {
            ["eventName"] = "OP: KESTREL RIDGE",
            ["sideName"] = "Task Force Raven",
            ["coLeaderEmails"] = new[] { "jo.park@example.com", " JO.PARK@example.com ", "marcus.lee@example.com" },
        };

        // First call: a preview, and nothing made.
        (JsonElement preview, bool isError) = await CallAsync(bot, "create_faction_plan", args);
        isError.Should().BeFalse(preview.ToString());
        preview.GetProperty("status").GetString().Should().Be("needsConfirm");
        preview.GetProperty("preview").GetProperty("invitationCount").GetInt32().Should().Be(2, "the repeat address is one person");
        preview.GetProperty("message").GetString().Should().Contain("2 co-leader invitations");
        string confirmToken = preview.GetProperty("confirmToken").GetString()!;
        (await OwnedAsync(me.Id)).Should().Be(0);
        (await _f.DbAsync(db => db.StaffInvites.CountAsync(i => i.InvitedByAccountId == me.Id))).Should().Be(0);
        _f.Email.Sent.Where(m => m.Subject.Contains("co-lead")).Should().BeEmpty("a preview mails nobody");

        // A changed argument with that token is refused, and makes nothing.
        var changed = new Dictionary<string, object?>(args) { ["coLeaderEmails"] = new[] { "someone.else@example.com" } };
        (JsonElement mismatch, bool mismatchError) = await CallAsync(bot, "create_faction_plan", WithToken(changed, confirmToken));
        mismatchError.Should().BeTrue();
        mismatch.GetProperty("reason").GetString().Should().Be("confirmMismatch");
        (await OwnedAsync(me.Id)).Should().Be(0);
        _f.Email.Sent.Where(m => m.Subject.Contains("co-lead")).Should().BeEmpty("a refused confirm mails nobody");

        // The confirm: the plan and both invitations.
        (JsonElement done, bool doneError) = await CallAsync(bot, "create_faction_plan", WithToken(args, confirmToken));
        doneError.Should().BeFalse(done.ToString());
        done.GetProperty("status").GetString().Should().Be("created");
        done.GetProperty("coLeadersInvited").GetInt32().Should().Be(2);
        Guid planId = done.GetProperty("plan").GetProperty("id").GetGuid();
        (await _f.DbAsync(db => db.StaffInvites.Where(i => i.FactionPlanId == planId).Select(i => i.Email).ToListAsync()))
            .Should().BeEquivalentTo("jo.park@example.com", "marcus.lee@example.com");

        // Each invitee got one email with the accept link: the only copy of the token.
        _f.Email.Sent.Where(m => m.Subject.Contains("co-lead")).Select(m => m.To)
            .Should().BeEquivalentTo("jo.park@example.com", "marcus.lee@example.com");

        // A replay makes no second plan.
        (JsonElement replay, bool replayError) = await CallAsync(bot, "create_faction_plan", WithToken(args, confirmToken));
        replayError.Should().BeTrue();
        replay.GetProperty("reason").GetString().Should().Be("confirmUsed");
        (await OwnedAsync(me.Id)).Should().Be(1);
        _f.Email.Sent.Count(m => m.Subject.Contains("co-lead")).Should().Be(2, "a replay sends no second mail");

        // The staff screen shows the same invitations the tool reported.
        JsonElement staff = await me.Client.GetFromJsonAsync<JsonElement>($"api/plans/{planId}/staff");
        staff.GetProperty("invites").GetArrayLength().Should().Be(2);
    }

    [Fact]
    public async Task The_preview_says_how_many_go_out_when_more_than_ten_are_asked()
    {
        (_, HttpClient bot) = await AssistantAsync();
        string[] twelve = Enumerable.Range(1, 12).Select(i => $"leader{i}@example.com").ToArray();
        (JsonElement preview, _) = await CallAsync(bot, "create_faction_plan",
            new { eventName = "OP", sideName = "Raven", coLeaderEmails = twelve });
        preview.GetProperty("preview").GetProperty("invitationCount").GetInt32().Should().Be(10);
        preview.GetProperty("preview").GetProperty("leftOutOverTheLimit").GetInt32().Should().Be(2);
    }

    [Fact]
    public async Task A_read_token_cannot_create_a_plan()
    {
        (Person me, HttpClient bot) = await AssistantAsync(scope: "read");
        (JsonElement answer, bool isError) = await CallAsync(bot, "create_faction_plan", new { eventName = "OP", sideName = "Raven" });
        isError.Should().BeTrue();
        answer.GetProperty("reason").GetString().Should().Be("readOnlyToken");
        (await OwnedAsync(me.Id)).Should().Be(0);

        // Control: the same account's write token can.
        HttpClient writer = _f.ClientWith(_f.Tracking.ApiToken(me.Id, me.Email, scope: "write"));
        (JsonElement made, bool madeError) = await CallAsync(writer, "create_faction_plan", new { eventName = "OP", sideName = "Raven" });
        madeError.Should().BeFalse(made.ToString());
        (await OwnedAsync(me.Id)).Should().Be(1);
    }

    private static Dictionary<string, object?> WithToken(Dictionary<string, object?> args, string token) =>
        new(args) { ["confirmToken"] = token };
}
