using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using MilsimPlanning.Api.Accounts;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Accounts;

/// <summary>
/// #1127: an account deleted only in BLUFOR Tracking. Planning reads Tracking's deleted-account feed and
/// runs the same erase as Settings, Delete account. Each test has a control person who must not change.
/// The real feed is checked in MilsimPlanning.TrackingContract.Tests; here the feed is a stub.
/// </summary>
public class AccountDeletionPollerTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    /// <summary>A feed stub: the rows it holds, and the cursors it was asked for.</summary>
    private sealed class StubFeed : ITrackingDeletionFeed
    {
        public List<TrackingDeletion> Rows { get; } = [];
        public List<long> Asked { get; } = [];
        public bool Off { get; set; }

        public Task<TrackingDeletionPage?> ReadAsync(long after, CancellationToken ct)
        {
            Asked.Add(after);
            if (Off) return Task.FromResult<TrackingDeletionPage?>(null);
            List<TrackingDeletion> page = Rows.Where(r => r.Seq > after).OrderBy(r => r.Seq).Take(2).ToList();
            long next = page.Count > 0 ? page[^1].Seq : after;
            return Task.FromResult<TrackingDeletionPage?>(new TrackingDeletionPage(page, next));
        }

        public void Delete(Guid userId) =>
            Rows.Add(new TrackingDeletion(Rows.Count + 1, userId, DateTimeOffset.UtcNow));
    }

    private AccountDeletionPoller Poller(StubFeed feed, TimeProvider? clock = null) =>
        new(_f.Services, feed, clock ?? TimeProvider.System, new ConfigurationBuilder().Build(),
            NullLogger<AccountDeletionPoller>.Instance);

    [Fact]
    public async Task An_account_deleted_in_Tracking_is_erased_in_Planning_and_a_control_is_not()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        (Person gone, Guid goneRow) = await _f.NewPlayerAsync(planId, name: "Dana Ruiz");
        (Person stays, Guid stayRow) = await _f.NewPlayerAsync(planId, name: "Sam Okoye");
        await _f.DbAsync(async db =>
        {
            foreach (Guid acct in new[] { gone.Id, stays.Id })
                db.McpToolCalls.Add(new McpToolCall { Id = Guid.NewGuid(), AccountId = acct, FactionPlanId = planId, Tool = "whoami", Via = "AI assistant (test)", Ok = true, At = DateTimeOffset.UtcNow });
            return await db.SaveChangesAsync();
        });

        var feed = new StubFeed();
        feed.Delete(gone.Id);
        (await Poller(feed).PollOnceAsync(CancellationToken.None)).Should().Be(1);

        // The same erase as Settings, Delete account (#1359).
        (await _f.DbAsync(db => db.Accounts.AnyAsync(a => a.Id == gone.Id))).Should().BeFalse();
        EventPlayer row = await _f.RowAsync(goneRow);
        row.Name.Should().Be("Dana Ruiz", "the leader typed this name and keeps it");
        row.Email.Should().BeNull();
        row.AccountId.Should().BeNull();
        (await _f.DbAsync(db => db.McpToolCalls.CountAsync(c => c.AccountId == gone.Id))).Should().Be(0);

        // The control person and the plan owner do not change.
        (await _f.DbAsync(db => db.Accounts.AnyAsync(a => a.Id == stays.Id))).Should().BeTrue();
        (await _f.DbAsync(db => db.Accounts.AnyAsync(a => a.Id == owner.Id))).Should().BeTrue();
        EventPlayer kept = await _f.RowAsync(stayRow);
        kept.Email.Should().Be(stays.Email);
        kept.AccountId.Should().Be(stays.Id);
        (await _f.DbAsync(db => db.McpToolCalls.CountAsync(c => c.AccountId == stays.Id))).Should().Be(1);
        (await stays.Client.GetAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Reading_the_same_deletion_again_changes_nothing()
    {
        (_, Guid planId) = await _f.NewPlanAsync();
        (Person gone, _) = await _f.NewPlayerAsync(planId);
        var feed = new StubFeed();
        feed.Delete(gone.Id);
        feed.Delete(Guid.NewGuid());   // an account Planning never had

        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        AccountDeletionPoller poller = Poller(feed, clock);
        (await poller.PollOnceAsync(CancellationToken.None)).Should().Be(1);

        // A full read from 0 sees both rows again. Neither is an error, and nothing more is erased.
        clock.Advance(AccountDeletionPoller.RescanEvery);
        (await poller.PollOnceAsync(CancellationToken.None)).Should().Be(0);
        feed.Asked.Should().Contain(0L);
    }

    [Fact]
    public async Task The_cursor_moves_on_and_a_full_read_from_0_comes_back_each_hour()
    {
        var feed = new StubFeed();
        for (int i = 0; i < 3; i++) feed.Delete(Guid.NewGuid());
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        AccountDeletionPoller poller = Poller(feed, clock);

        await poller.PollOnceAsync(CancellationToken.None);
        feed.Asked.Should().Equal(0L, 2L, 3L);   // pages of 2, then the empty read at the end

        feed.Asked.Clear();
        clock.Advance(AccountDeletionPoller.Every);
        await poller.PollOnceAsync(CancellationToken.None);
        feed.Asked.Should().Equal(3L);   // a normal poll starts at the cursor

        feed.Asked.Clear();
        clock.Advance(AccountDeletionPoller.RescanEvery);
        await poller.PollOnceAsync(CancellationToken.None);
        feed.Asked.First().Should().Be(0L, "a full read catches a row the cursor passed");
    }

    [Fact]
    public async Task With_the_feed_off_nothing_is_erased()
    {
        (_, Guid planId) = await _f.NewPlanAsync();
        (Person p, _) = await _f.NewPlayerAsync(planId);
        var feed = new StubFeed { Off = true };
        feed.Delete(p.Id);

        (await Poller(feed).PollOnceAsync(CancellationToken.None)).Should().BeNull();
        (await _f.DbAsync(db => db.Accounts.AnyAsync(a => a.Id == p.Id))).Should().BeTrue();
    }

    /// <summary>A handler that records the request and answers with a fixed status and body.</summary>
    private sealed class OneAnswer(HttpStatusCode status, string body = "") : HttpMessageHandler
    {
        public HttpRequestMessage? Seen { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen = request;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static TrackingDeletionFeed Client(OneAnswer handler, string? key) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://tracking.test/") },
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [TrackingDeletionFeed.KeyConfig] = key }).Build());

    [Fact]
    public async Task The_client_sends_the_key_and_the_cursor_and_reads_the_page()
    {
        Guid id = Guid.NewGuid();
        var h = new OneAnswer(HttpStatusCode.OK, $$"""{"items":[{"seq":7,"userId":"{{id}}","deletedAt":"2026-12-09T00:00:00Z"}],"next":7}""");
        TrackingDeletionPage? page = await Client(h, "the-key").ReadAsync(5, CancellationToken.None);

        page!.Items.Single().UserId.Should().Be(id);
        page.Next.Should().Be(7);
        h.Seen!.RequestUri!.PathAndQuery.Should().Be("/internal/planning/account-deletions?after=5");
        h.Seen.Headers.GetValues(TrackingDeletionFeed.KeyHeader).Single().Should().Be("the-key");
        h.Seen.Headers.Authorization.Should().BeNull("the feed takes no user token");
    }

    [Fact]
    public async Task The_client_reads_404_as_off_401_as_a_key_mismatch_and_sends_nothing_without_a_key()
    {
        (await Client(new OneAnswer(HttpStatusCode.NotFound), "k").ReadAsync(0, CancellationToken.None)).Should().BeNull();

        Func<Task> refused = () => Client(new OneAnswer(HttpStatusCode.Unauthorized), "k").ReadAsync(0, CancellationToken.None);
        await refused.Should().ThrowAsync<TrackingUnavailableException>();

        var none = new OneAnswer(HttpStatusCode.OK, """{"items":[],"next":0}""");
        (await Client(none, null).ReadAsync(0, CancellationToken.None)).Should().BeNull();
        none.Seen.Should().BeNull("with no key configured the client does not call Tracking");
    }

    // ── Loud, not silent (#1127 follow-up) ────────────────────────────────────────────────────────
    // In production the only sign of "on" was the ABSENCE of the "off" line. These pin both lines, the
    // health field, and that the key itself never appears.

    private sealed class ListLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel level) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel level, Microsoft.Extensions.Logging.EventId id,
            TState state, Exception? ex, Func<TState, Exception?, string> format) => Lines.Add($"{level}: {format(state, ex)}");
    }

    private async Task<List<string>> StartLinesAsync(string? key)
    {
        var log = new ListLogger<AccountDeletionPoller>();
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [TrackingDeletionFeed.KeyConfig] = key }).Build();
        var poller = new AccountDeletionPoller(_f.Services, new StubFeed { Off = true }, new FakeTimeProvider(), cfg, log);
        await poller.StartAsync(CancellationToken.None);
        await Task.Delay(200);
        await poller.StopAsync(CancellationToken.None);
        return log.Lines;
    }

    [Fact]
    public async Task The_poller_says_once_that_it_is_on_and_never_logs_the_key()
    {
        List<string> on = await StartLinesAsync("secret-feed-key-7f3a");
        on.Should().ContainSingle(l => l.StartsWith("Information: Account deletion poller is on"));
        on.Should().NotContain(l => l.Contains("is off"));
        on.Should().NotContain(l => l.Contains("secret-feed-key-7f3a"), "the key never goes to a log");

        // Control: without the key it says off, and not on.
        List<string> off = await StartLinesAsync(null);
        off.Should().ContainSingle(l => l.Contains("Account deletion poller is off"));
        off.Should().NotContain(l => l.Contains("is on"));
    }

    private static async Task<(HttpStatusCode Code, string Body)> HealthAsync(PlanningApiFactory f)
    {
        HttpResponseMessage res = await f.ClientWith(null).GetAsync("api/health");
        return (res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Health_reports_the_account_feed_on_or_off_and_never_the_key()
    {
        (HttpStatusCode offCode, string offBody) = await HealthAsync(_f);
        System.Text.Json.JsonDocument.Parse(offBody).RootElement.GetProperty("account_feed").GetString().Should().Be("off");

        await using var keyed = new PlanningApiFactory(pg.ConnectionString,
            new Dictionary<string, string?> { [TrackingDeletionFeed.KeyConfig] = "secret-feed-key-9c1d" });
        (HttpStatusCode onCode, string onBody) = await HealthAsync(keyed);
        System.Text.Json.JsonDocument.Parse(onBody).RootElement.GetProperty("account_feed").GetString().Should().Be("on");
        onBody.Should().NotContain("secret-feed-key-9c1d");
        onCode.Should().Be(offCode, "the feed is reported, it does not change the health result");
    }
}
