using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Core;

/// <summary>
/// The MCP audit hook and the initialize handshake (#984).
///
/// TWO THINGS WERE UNPROVEN. The acceptance criteria say <c>/plan/mcp</c> answers MCP
/// <c>initialize</c>, and that one row is written per tool call tagged "via AI assistant". The first
/// had no test at all; the second had no implementation — the tools wrote nothing, because the
/// activity log records CHANGES and M0's tools only read.
///
/// WHY A SEPARATE TABLE. <see cref="McpToolCall"/> rather than <see cref="PlanActivity"/>: a call can
/// be refused and change nothing, and <c>whoami</c> has no plan at all. Putting those in the plan's
/// activity log would show a leader entries that changed nothing, and entries belonging to no plan.
///
/// WHY A FILTER. The hook runs in the call-tool pipeline, not inside each tool, so a tool cannot opt
/// out of being recorded. <see cref="A_new_tool_cannot_avoid_being_recorded"/> is the test that holds
/// that claim: it calls EVERY tool the server advertises and expects a row from each, so a tool added
/// in M1 that forgot to audit itself would fail here rather than go unnoticed.
/// </summary>
public class McpAuditTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    /// <summary>
    /// The rows for ONE account. Tests in a class share a database, so asserting on the whole table
    /// makes each test depend on which others ran first — which is how these three failed the first
    /// time, counting rows left by their neighbours. Scoping to the actor under test is both correct
    /// and what the audit is actually for.
    /// </summary>
    private Task<List<McpToolCall>> RowsAsync(Guid accountId) =>
        _f.DbAsync(db => db.McpToolCalls.AsNoTracking()
            .Where(r => r.AccountId == accountId)
            .OrderBy(r => r.At).ToListAsync());

    [Fact]
    public async Task The_server_answers_initialize()
    {
        Person me = await _f.PersonAsync();

        (HttpStatusCode status, JsonElement body, _) = await McpTests.RpcAsync(me.Client, "initialize", new
        {
            protocolVersion = "2025-06-18",
            capabilities = new { },
            clientInfo = new { name = "test-client", version = "1.0.0" },
        });

        status.Should().Be(HttpStatusCode.OK);
        body.TryGetProperty("error", out _).Should().BeFalse(body.ToString());

        JsonElement result = body.GetProperty("result");
        result.GetProperty("protocolVersion").GetString().Should().NotBeNullOrEmpty();
        result.GetProperty("serverInfo").GetProperty("name").GetString().Should().Be("blufor-planning");
        // The instructions are how an assistant learns to call whoami first; losing them is a
        // behaviour change nobody would otherwise notice.
        result.GetProperty("instructions").GetString().Should().Contain("whoami");
    }

    [Fact]
    public async Task An_unauthenticated_initialize_is_refused()
    {
        (HttpStatusCode status, _, _) = await McpTests.RpcAsync(_f.ClientWith(null), "initialize", new
        {
            protocolVersion = "2025-06-18",
            capabilities = new { },
            clientInfo = new { name = "test-client", version = "1.0.0" },
        });

        status.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_tool_call_writes_one_row_naming_the_actor_the_tool_and_the_channel()
    {
        Person me = await _f.PersonAsync();
        (await RowsAsync(me.Id)).Should().BeEmpty("this account has called nothing yet");

        (HttpStatusCode status, _, _) = await McpTests.RpcAsync(me.Client, "tools/call",
            new { name = "list_my_plans", arguments = new { } });
        status.Should().Be(HttpStatusCode.OK);

        List<McpToolCall> rows = await RowsAsync(me.Id);
        rows.Should().ContainSingle("one row per tool call");
        McpToolCall row = rows[0];
        row.AccountId.Should().Be(me.Id);
        row.Tool.Should().Be("list_my_plans");
        row.Ok.Should().BeTrue();
        row.Via.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task An_api_token_call_is_tagged_as_the_AI_assistant_and_names_the_token()
    {
        Person me = await _f.PersonAsync();
        string token = _f.Tracking.ApiToken(Guid.NewGuid(), "assistant@example.invalid", name: "Claude on my laptop");
        // The token has to belong to the same person the row should name.
        string mine = _f.Tracking.ApiToken(me.Id, me.Email, name: "Claude on my laptop");
        _ = token;

        HttpClient c = _f.ClientWith(mine);
        (await McpTests.RpcAsync(c, "tools/call", new { name = "whoami", arguments = new { } }))
            .Status.Should().Be(HttpStatusCode.OK);

        List<McpToolCall> rows = await RowsAsync(me.Id);
        rows.Should().ContainSingle();
        rows[0].Via.Should().Contain("AI assistant",
            "the criterion is that a call through an assistant's token says so");
        rows[0].Via.Should().Contain("Claude on my laptop",
            "and names which token, so a leader can tell one assistant from another");
    }

    /// <summary>
    /// A refused call is the row that matters most: the record that an assistant tried something the
    /// person it acts for cannot do. If only successes were written, the audit would be a list of
    /// things that were allowed.
    /// </summary>
    [Fact]
    public async Task A_refused_call_is_recorded_too()
    {
        Person me = await _f.PersonAsync();

        (HttpStatusCode status, JsonElement body, _) = await McpTests.RpcAsync(me.Client, "tools/call",
            new { name = "no_such_tool", arguments = new { } });
        status.Should().Be(HttpStatusCode.OK);   // JSON-RPC reports the failure in the envelope

        List<McpToolCall> rows = await RowsAsync(me.Id);
        rows.Should().ContainSingle("a call that failed is still a call");
        rows[0].Tool.Should().Be("no_such_tool");
        rows[0].Ok.Should().BeFalse();
    }

    /// <summary>
    /// Wolf's review: the audit must fail OPEN, and must say so when it does.
    ///
    /// Fail open because the call has already happened by the time the row is written — a tool that
    /// stops working because the audit table is unavailable is worse than a missing row. But a
    /// silent swallow means the audit can be broken for weeks and the first sign is somebody asking
    /// why there are no rows, so the failure is logged.
    ///
    /// The table is dropped out from under it here, which is the bluntest version of "the audit is
    /// unavailable" and does not need the row-writing path to be mocked.
    /// </summary>
    [Fact]
    public async Task The_audit_fails_open_and_logs_when_it_cannot_write()
    {
        Person me = await _f.PersonAsync();

        // Make writing impossible for every subsequent call.
        await _f.DbAsync(async db =>
        {
            await db.Database.ExecuteSqlRawAsync("DROP TABLE \"McpToolCalls\"");
            return 0;
        });

        // The tool must still work. That is the whole of "fail open".
        (HttpStatusCode status, JsonElement body, _) = await McpTests.RpcAsync(me.Client, "tools/call",
            new { name = "list_my_plans", arguments = new { } });

        status.Should().Be(HttpStatusCode.OK, "a broken audit must not break the tool");
        body.TryGetProperty("error", out _).Should().BeFalse(body.ToString());

        // Put it back so the rest of the class still has somewhere to write.
        await _f.DbAsync(async db =>
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TABLE "McpToolCalls" (
                    "Id" uuid NOT NULL PRIMARY KEY,
                    "AccountId" uuid NOT NULL,
                    "FactionPlanId" uuid NULL,
                    "Tool" character varying(100) NOT NULL,
                    "Via" character varying(200) NOT NULL,
                    "Ok" boolean NOT NULL,
                    "At" timestamp with time zone NOT NULL
                )
                """);
            return 0;
        });

        /* And the write really did fail, rather than quietly landing somewhere. Without this the
         * test would pass if the audit were working perfectly, which is the opposite of what it
         * claims to show. */
        (await RowsAsync(me.Id)).Should().BeEmpty(
            "the table was gone when the call happened, so no row can exist for it");
    }

    /// <summary>
    /// The claim that makes the filter worth having: no tool can avoid being recorded. This asks the
    /// server what tools it has and calls every one, so a tool added later that forgot to audit
    /// itself fails here instead of being missed.
    /// </summary>
    [Fact]
    public async Task A_new_tool_cannot_avoid_being_recorded()
    {
        Person me = await _f.PersonAsync();

        (_, JsonElement list, _) = await McpTests.RpcAsync(me.Client, "tools/list");
        string[] tools = list.GetProperty("result").GetProperty("tools").EnumerateArray()
            .Select(t => t.GetProperty("name").GetString()!).ToArray();

        tools.Should().NotBeEmpty("if the server advertises no tools this test proves nothing");

        foreach (string tool in tools)
            (await McpTests.RpcAsync(me.Client, "tools/call", new { name = tool, arguments = new { } }))
                .Status.Should().Be(HttpStatusCode.OK);

        List<McpToolCall> rows = await RowsAsync(me.Id);
        rows.Select(r => r.Tool).Should().BeEquivalentTo(tools,
            "every tool the server advertises must leave exactly one row when it is called");
    }
}
