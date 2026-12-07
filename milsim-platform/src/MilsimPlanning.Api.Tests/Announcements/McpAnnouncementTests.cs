using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Announcements;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;
using MilsimPlanning.Api.Tests.Plans;

namespace MilsimPlanning.Api.Tests.Announcements;

/// <summary>The copy formatters, with the same cases as web/src/lib/__tests__/announceCopy.test.ts (#1035, #1036).</summary>
public class AnnouncementCopyTests
{
    private const string Link = "https://blufor.hexception.com/plan/plans/0b6f2c1e";

    [Fact]
    public void Sms_size_counts_GSM7_extension_characters_and_UCS2()
    {
        AnnouncementCopy.Size(new string('a', 160)).Should().Be(new SmsSize("gsm7", 160, 1));
        AnnouncementCopy.Size(new string('a', 161)).Segments.Should().Be(2);
        AnnouncementCopy.Size(new string('a', 306)).Segments.Should().Be(2);
        AnnouncementCopy.Size(new string('a', 307)).Segments.Should().Be(3);
        AnnouncementCopy.Size(new string('€', 80)).Should().Be(new SmsSize("gsm7", 160, 1));
        AnnouncementCopy.Size(new string('a', 69) + "—").Should().Be(new SmsSize("ucs2", 70, 1));
        AnnouncementCopy.Size(new string('a', 70) + "—").Segments.Should().Be(2);
    }

    [Fact]
    public void The_copies_match_the_web_page()
    {
        AnnouncementCopy.Facebook("Gate moves to 06:30", "Raven forms up at FOB North at 08:15.\n\n- BARON", "Task Force Raven", Link)
            .Should().Be($"Gate moves to 06:30\n\nRaven forms up at FOB North at 08:15.\n\n- BARON\n\n- Task Force Raven\n{Link}");
        GroupText g = AnnouncementCopy.GroupTextFor("Gate moves to 06:30", "Game start does not change.\nForm up 08:15.", Link);
        g.Text.Should().Be($"Gate moves to 06:30: Game start does not change. Form up 08:15.\n{Link}");
        g.Shortened.Should().BeFalse();
        AnnouncementCopy.GroupTextFor("“Gate” moves", "It’s 06:30 — not 07:00.", Link).Size.Encoding.Should().Be("gsm7");
    }

    [Fact]
    public void A_long_group_text_is_cut_at_a_word_or_marked_longer()
    {
        GroupText cut = AnnouncementCopy.GroupTextFor("Night op kit list", string.Join(' ', Enumerable.Range(0, 120).Select(i => $"word{i}")), Link);
        cut.Shortened.Should().BeTrue();
        cut.Longer.Should().BeFalse();
        cut.Size.Segments.Should().BeLessThanOrEqualTo(AnnouncementCopy.MaxSegments);
        cut.Text.Should().EndWith($"... More: {Link}").And.MatchRegex(@"word\d+\.\.\. More");

        AnnouncementCopy.GroupTextFor(new string('S', 400), "body", Link).Longer.Should().BeTrue();
    }
}

/// <summary>The MCP tool <c>draft_announcement</c> (#1036): a draft by default, and a send only after the confirm step.</summary>
public class McpAnnouncementTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;
    private HttpClient _bot = null!;
    private Person _viper = null!;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync();
        (_viper, _) = await _f.NewPlayerAsync(_planId, "Dana Ruiz", "VIPER");
        _bot = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Claude", scope: "write"));
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private Task<(JsonElement Answer, bool IsError)> ToolAsync(object args, HttpClient? c = null) =>
        McpCreatePlanTests.CallAsync(c ?? _bot, "draft_announcement", args);

    private Task<int> BlastsAsync() => _f.DbAsync(db => db.NotificationBlasts.CountAsync(b => b.FactionPlanId == _planId));

    [Fact]
    public async Task The_tool_is_registered_with_an_input_schema_and_a_description()
    {
        (_, JsonElement list, _) = await McpTests.RpcAsync(_bot, "tools/list");
        JsonElement tool = list.GetProperty("result").GetProperty("tools").EnumerateArray().Single(t => t.GetProperty("name").GetString() == "draft_announcement");
        tool.GetProperty("description").GetString().Should().Contain("confirmToken").And.Contain("stores and sends nothing");
        JsonElement schema = tool.GetProperty("inputSchema");
        schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).Should().Contain(["planId", "subject", "body", "audience", "send", "confirmToken"]);
        schema.GetProperty("required").EnumerateArray().Select(r => r.GetString()).Should().BeEquivalentTo("planId", "subject", "body");
    }

    [Fact]
    public async Task A_draft_returns_the_copies_and_stores_and_sends_nothing()
    {
        (JsonElement answer, bool isError) = await ToolAsync(new { planId = _planId, subject = "Gate moves to 06:30", body = "Game start does not change." });
        isError.Should().BeFalse(answer.ToString());
        answer.GetProperty("status").GetString().Should().Be("draft");
        JsonElement draft = answer.GetProperty("draft");
        draft.GetProperty("facebookCopy").GetString().Should().StartWith("Gate moves to 06:30\n\nGame start does not change.\n\n- Task Force Raven\nhttp")
            .And.EndWith($"/plan/plans/{_planId}");
        draft.GetProperty("groupText").GetProperty("segments").GetInt32().Should().Be(1);

        // The count is the one the page's compose card shows for the same account.
        JsonElement compose = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/announcements/compose");
        draft.GetProperty("emailCount").GetInt32().Should().Be(compose.GetProperty("audiences")[0].GetProperty("emailCount").GetInt32()).And.Be(1);

        (await BlastsAsync()).Should().Be(0);
        (await _f.DbAsync(db => db.McpConfirmations.CountAsync(c => c.AccountId == _owner.Id))).Should().Be(0);
        _f.Email.Sent.Should().NotContain(m => m.To == _viper.Email && m.Subject.Contains("Gate moves"));
    }

    [Fact]
    public async Task Sending_needs_the_confirm_and_happens_once()
    {
        var args = new Dictionary<string, object?> { ["planId"] = _planId, ["subject"] = "Gate moves to 06:30", ["body"] = "Form up 08:15.", ["send"] = true };

        (JsonElement preview, bool isError) = await ToolAsync(args);
        isError.Should().BeFalse(preview.ToString());
        preview.GetProperty("status").GetString().Should().Be("needsConfirm");
        preview.GetProperty("message").GetString().Should().Contain("emails this to 1 person");
        (await BlastsAsync()).Should().Be(0, "send without a confirm sends nothing");
        string token = preview.GetProperty("confirmToken").GetString()!;

        (JsonElement changed, bool changedError) = await ToolAsync(new Dictionary<string, object?>(args) { ["body"] = "Something else.", ["confirmToken"] = token });
        changedError.Should().BeTrue();
        changed.GetProperty("reason").GetString().Should().Be("confirmMismatch");
        (await BlastsAsync()).Should().Be(0);

        (JsonElement sent, bool sentError) = await ToolAsync(new Dictionary<string, object?>(args) { ["confirmToken"] = token });
        sentError.Should().BeFalse(sent.ToString());
        sent.GetProperty("recipients").GetInt32().Should().Be(1);
        await _f.Email.WaitForAsync(m => m.To == _viper.Email && m.Subject.Contains("Gate moves to 06:30"));

        (JsonElement replay, _) = await ToolAsync(new Dictionary<string, object?>(args) { ["confirmToken"] = token });
        replay.GetProperty("reason").GetString().Should().Be("confirmUsed");
        (await BlastsAsync()).Should().Be(1);

        // In the activity as the assistant.
        (await _f.DbAsync(db => db.PlanActivities.AnyAsync(a => a.FactionPlanId == _planId && a.Action == "announcement.sent" && a.Via == "AI assistant (Claude)")))
            .Should().BeTrue();
    }

    [Fact]
    public async Task A_read_token_may_draft_but_not_send_and_a_player_may_do_neither()
    {
        HttpClient reader = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, scope: "read"));
        (await ToolAsync(new { planId = _planId, subject = "s", body = "b" }, reader)).IsError.Should().BeFalse();
        (await ToolAsync(new { planId = _planId, subject = "s", body = "b", send = true }, reader)).Answer.GetProperty("reason").GetString().Should().Be("readOnlyToken");

        HttpClient player = _f.ClientWith(_f.Tracking.ApiToken(_viper.Id, _viper.Email, scope: "write"));
        (await ToolAsync(new { planId = _planId, subject = "s", body = "b" }, player)).Answer.GetProperty("reason").GetString().Should().Be("forbidden");
        (await BlastsAsync()).Should().Be(0);
    }
}
