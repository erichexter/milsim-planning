using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;
using MilsimPlanning.Api.Tests.Plans;

namespace MilsimPlanning.Api.Tests.Import;

/// <summary>
/// The MCP tool <c>import_roster</c> (#1018), through /plan/mcp with an AI assistant's token, on the
/// library's own ticket-export fixture (300 rows with prices, cards and billing addresses).
///
/// <para>The tool and the screen must give the same answer for the same account (BUILD-PLAN 3.3),
/// so the dry run is compared with the web preview of the same file, and the refusals with the web
/// routes' refusals.</para>
/// </summary>
public class McpImportRosterTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;
    private HttpClient _bot = null!;

    private const string Paste = "Name\tEmail\tCallsign\nAva Brennan\tava.brennan@example.com\tVIPER\nCole Reed\tcole.reed@example.com\tKNOX\nMara Lane\t\tDUKE\n";

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync(confirmOwner: true, shortName: "BLUFOR");
        _bot = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Claude", scope: "write"));
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private static string FixturePath(string name) => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
        "..", "..", "..", "..", "MilsimPlanning.Import.Tests", "Fixtures", name));

    private static async Task<string> TicketsBase64()
    {
        string path = FixturePath("kestrel-ridge-tickets.csv");
        File.Exists(path).Should().BeTrue("the ticket-export fixture has to exist for these tests to mean anything");
        return Convert.ToBase64String(await File.ReadAllBytesAsync(path));
    }

    private Task<(JsonElement Answer, bool IsError)> ToolAsync(object args, HttpClient? as_ = null) =>
        McpCreatePlanTests.CallAsync(as_ ?? _bot, "import_roster", args);

    private Task<int> RosterCountAsync() => _f.DbAsync(db => db.EventPlayers.CountAsync(p => p.FactionPlanId == _planId));

    [Fact]
    public async Task The_tool_is_registered_with_an_input_schema_and_a_description()
    {
        (_, JsonElement list, _) = await McpTests.RpcAsync(_bot, "tools/list");
        JsonElement tool = list.GetProperty("result").GetProperty("tools").EnumerateArray()
            .Single(t => t.GetProperty("name").GetString() == "import_roster");
        tool.GetProperty("description").GetString().Should().Contain("DRY RUN").And.Contain("confirmToken");
        JsonElement schema = tool.GetProperty("inputSchema");
        schema.GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .Should().Contain(["planId", "text", "fileBase64", "fileName", "apply", "confirmToken"]);
        schema.GetProperty("required").EnumerateArray().Select(r => r.GetString()).Should().BeEquivalentTo("planId");
    }

    [Fact]
    public async Task A_dry_run_is_the_default_stores_nothing_and_matches_the_web_preview()
    {
        string file = await TicketsBase64();
        (JsonElement answer, bool isError) = await ToolAsync(new { planId = _planId, fileBase64 = file, fileName = "kestrel-ridge-tickets.csv" });
        isError.Should().BeFalse(answer.ToString());
        answer.GetProperty("status").GetString().Should().Be("dryRun");
        answer.GetProperty("stored").GetBoolean().Should().BeFalse();

        // Nothing stored: no roster rows, no confirmation, no activity entry.
        (await RosterCountAsync()).Should().Be(0);
        (await _f.DbAsync(db => db.McpConfirmations.CountAsync(c => c.AccountId == _owner.Id))).Should().Be(0);
        (await _f.DbAsync(db => db.PlanActivities.CountAsync(a => a.FactionPlanId == _planId && a.Action == "roster.imported"))).Should().Be(0);

        // The screen's answer: the web preview of the same file, for the same account.
        using var content = new MultipartFormDataContent();
        var bytes = new ByteArrayContent(Convert.FromBase64String(file));
        bytes.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        content.Add(bytes, "file", "kestrel-ridge-tickets.csv");
        JsonElement web = await (await _owner.Client.PostAsync($"api/plans/{_planId}/import/preview", content)).JsonAsync();
        JsonElement s = web.GetProperty("summary"), p = answer.GetProperty("preview");
        p.GetProperty("newPlayers").GetInt32().Should().Be(s.GetProperty("newPlayers").GetInt32()).And.BeGreaterThan(50);
        p.GetProperty("updates").GetInt32().Should().Be(s.GetProperty("updatesAndMergedRepeats").GetInt32());
        p.GetProperty("placesToClaim").GetInt32().Should().Be(s.GetProperty("placesToClaim").GetInt32());
        p.GetProperty("callsignsToFix").GetInt32().Should().Be(s.GetProperty("callsignsToFix").GetInt32());
        p.GetProperty("rowsTotal").GetInt32().Should().Be(web.GetProperty("players").GetArrayLength());
        p.GetProperty("rowsShown").GetInt32().Should().Be(50);
    }

    /// <summary>
    /// The assistant gets the roster fields, never the payment and contact fields a ticket export
    /// carries. The guard first proves the reply holds real imported text, so an empty reply cannot pass.
    /// </summary>
    [Fact]
    public async Task The_reply_carries_no_payment_or_order_data()
    {
        (JsonElement answer, _) = await ToolAsync(new { planId = _planId, fileBase64 = await TicketsBase64(), fileName = "tickets.csv" });
        string text = answer.ToString();   // the whole reply, so a field added anywhere is caught
        text.Should().Contain("@example.com").And.Contain("Brennan");
        text.Should().NotContain("TK-20001", "an order number belongs to the ticket vendor");
        text.Should().NotContain("Example Road", "a billing address is not roster data");
        text.Should().NotContain("95.00", "a price is not roster data");
        text.Should().NotContain("**** 4242", "a card is not roster data");
    }

    [Fact]
    public async Task A_second_import_of_the_same_names_names_them_and_skips_them()
    {
        // #1147: the assistant has no "Add them anyway", so it must SAY which names it skips.
        async Task<JsonElement> ImportAsync()
        {
            var args = new Dictionary<string, object?> { ["planId"] = _planId, ["text"] = Paste, ["apply"] = true };
            (JsonElement ask, _) = await ToolAsync(args);
            (JsonElement done, bool err) = await ToolAsync(new Dictionary<string, object?>(args)
                { ["confirmToken"] = ask.GetProperty("confirmToken").GetString() });
            err.Should().BeFalse(done.ToString());
            return ask;
        }

        JsonElement first = await ImportAsync();
        first.GetProperty("preview").GetProperty("alreadyOnList").GetArrayLength().Should().Be(0, "control: nothing is there yet");
        (await RosterCountAsync()).Should().Be(3);

        JsonElement second = await ImportAsync();
        second.GetProperty("preview").GetProperty("alreadyOnList")[0].GetString().Should().Be("Mara Lane");
        second.GetProperty("message").GetString().Should().Contain("Mara Lane");
        (await RosterCountAsync()).Should().Be(3, "the open place for Mara Lane is not made twice");
    }

    [Fact]
    public async Task The_commit_needs_its_own_confirm_and_happens_once()
    {
        var args = new Dictionary<string, object?> { ["planId"] = _planId, ["text"] = Paste, ["apply"] = true };

        (JsonElement preview, bool isError) = await ToolAsync(args);
        isError.Should().BeFalse(preview.ToString());
        preview.GetProperty("status").GetString().Should().Be("needsConfirm");
        preview.GetProperty("stored").GetBoolean().Should().BeFalse();
        preview.GetProperty("message").GetString().Should().Contain("1 places to claim");
        (await RosterCountAsync()).Should().Be(0, "apply without a confirm stores nothing");
        string token = preview.GetProperty("confirmToken").GetString()!;

        (JsonElement done, bool doneError) = await ToolAsync(new Dictionary<string, object?>(args) { ["confirmToken"] = token });
        doneError.Should().BeFalse(done.ToString());
        done.GetProperty("status").GetString().Should().Be("imported");
        done.GetProperty("added").GetInt32().Should().Be(2);
        done.GetProperty("placesToClaim").GetInt32().Should().Be(1);
        done.GetProperty("emailed").GetInt32().Should().Be(0);
        done.ToString().Should().NotContain("token\"", "claim tokens are credentials and are not sent to the assistant");
        (await RosterCountAsync()).Should().Be(3);

        // A replay is refused and duplicates nobody.
        (JsonElement replay, bool replayError) = await ToolAsync(new Dictionary<string, object?>(args) { ["confirmToken"] = token });
        replayError.Should().BeTrue();
        replay.GetProperty("reason").GetString().Should().Be("confirmUsed");
        (await RosterCountAsync()).Should().Be(3);

        // Nobody was emailed, and the change is in the activity via the assistant.
        _f.Email.Sent.Where(m => m.To.Contains("brennan") || m.To.Contains("reed")).Should().BeEmpty();
        JsonElement[] activity = (await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/activity")).EnumerateArray().ToArray();
        activity.Should().Contain(e => e.GetProperty("action").GetString() == "roster.imported"
                                       && e.GetProperty("via").GetString() == "AI assistant (Claude)");
        activity.Should().Contain(e => e.GetProperty("action").GetString() == "import_roster" && e.GetProperty("kind").GetString() == "assistantCall");
    }

    [Fact]
    public async Task Running_the_same_import_twice_duplicates_nobody()
    {
        for (int run = 0; run < 2; run++)
        {
            var args = new Dictionary<string, object?> { ["planId"] = _planId, ["text"] = "Name\tEmail\tCallsign\nAva Brennan\tava.brennan@example.com\tVIPER\n", ["apply"] = true };
            (JsonElement preview, _) = await ToolAsync(args);
            (JsonElement done, bool isError) = await ToolAsync(new Dictionary<string, object?>(args) { ["confirmToken"] = preview.GetProperty("confirmToken").GetString() });
            isError.Should().BeFalse(done.ToString());
        }
        (await RosterCountAsync()).Should().Be(1, "the commit is idempotent on (plan, email)");
    }

    [Fact]
    public async Task A_roster_change_after_the_preview_or_a_changed_input_is_refused()
    {
        var args = new Dictionary<string, object?> { ["planId"] = _planId, ["text"] = Paste, ["apply"] = true };
        (JsonElement preview, _) = await ToolAsync(args);
        string token = preview.GetProperty("confirmToken").GetString()!;

        (JsonElement other, bool otherError) = await ToolAsync(new Dictionary<string, object?>(args)
        {
            ["text"] = Paste + "Extra Person\textra@example.com\tGHOST\n",
            ["confirmToken"] = token,
        });
        otherError.Should().BeTrue();
        other.GetProperty("reason").GetString().Should().Be("confirmMismatch");

        await _f.AddRosterRowAsync(_planId, "cole.reed@example.com", "Cole Reed");
        (JsonElement changed, bool changedError) = await ToolAsync(new Dictionary<string, object?>(args) { ["confirmToken"] = token });
        changedError.Should().BeTrue();
        changed.GetProperty("reason").GetString().Should().Be("planChanged");
        (await RosterCountAsync()).Should().Be(1, "only the row added by hand; the import never ran");
    }

    [Fact]
    public async Task A_read_token_may_dry_run_but_not_import()
    {
        HttpClient reader = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, scope: "read"));
        (JsonElement dry, bool dryError) = await ToolAsync(new { planId = _planId, text = Paste }, reader);
        dryError.Should().BeFalse(dry.ToString());

        (JsonElement apply, bool applyError) = await ToolAsync(new { planId = _planId, text = Paste, apply = true }, reader);
        applyError.Should().BeTrue();
        apply.GetProperty("reason").GetString().Should().Be("readOnlyToken");
        (await _f.DbAsync(db => db.McpConfirmations.CountAsync(c => c.AccountId == _owner.Id))).Should().Be(0);
    }

    [Fact]
    public async Task A_player_and_a_stranger_get_the_same_refusal_as_on_the_web()
    {
        (Person player, _) = await _f.NewPlayerAsync(_planId);
        Person stranger = await _f.PersonAsync();

        foreach ((Person who, string expected) in new[] { (player, "forbidden"), (stranger, "notFound") })
        {
            HttpResponseMessage web = await who.Client.PostAsJsonAsync($"api/plans/{_planId}/import/preview-text", new { text = Paste });
            (await web.ReasonAsync()).Should().Be(expected);

            HttpClient bot = _f.ClientWith(_f.Tracking.ApiToken(who.Id, who.Email, scope: "write"));
            (JsonElement answer, bool isError) = await ToolAsync(new { planId = _planId, text = Paste }, bot);
            isError.Should().BeTrue();
            answer.GetProperty("reason").GetString().Should().Be(expected, "the tool and the web must agree");
        }
        (await RosterCountAsync()).Should().Be(1, "only the player's own row");
    }

    [Fact]
    public async Task Bad_input_is_refused_with_a_reason()
    {
        (JsonElement neither, _) = await ToolAsync(new { planId = _planId });
        neither.GetProperty("reason").GetString().Should().Be("oneSource");
        (JsonElement both, _) = await ToolAsync(new { planId = _planId, text = Paste, fileBase64 = "QQ==", fileName = "a.csv" });
        both.GetProperty("reason").GetString().Should().Be("oneSource");
        (JsonElement noName, _) = await ToolAsync(new { planId = _planId, fileBase64 = "QQ==" });
        noName.GetProperty("reason").GetString().Should().Be("noFileName");
        (JsonElement junk, _) = await ToolAsync(new { planId = _planId, fileBase64 = "not base64!", fileName = "a.csv" });
        junk.GetProperty("reason").GetString().Should().Be("badBase64");
        (JsonElement pdf, _) = await ToolAsync(new { planId = _planId, fileBase64 = "QQ==", fileName = "roster.pdf" });
        pdf.GetProperty("reason").GetString().Should().Be("unreadableFile");
    }
}
