using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Send;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// The sender's Tracking API token (#1049): made in their session, sealed at rest, never shown or
/// logged, scoped to the sender, revoked at their next sign-in.
///
/// <para>THE FAKE TRACKING behaves as the real one does where it matters (see
/// <see cref="FakeTrackingTokens"/>): API tokens are refused under /auth, the 50-token refusal is a 400
/// with no reason, the secret is in the create answer once. Every secret it ever makes is kept, so a
/// test can search a response, a log or the database for it. The control in each such search is a
/// positive result somewhere else, so "found nothing" cannot mean "looked at nothing".</para>
/// </summary>
public class SenderTokenTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    private FakeTrackingTokens Tracking => _f.TrackingApi.Tokens!;
    private string Route => $"api/plans/{_planId}/send/token";
    private static string Bearer(Person p) => p.Client.DefaultRequestHeaders.Authorization!.Parameter!;

    private IEnumerable<SeenRequest> Seen(string method, string pathStart) =>
        _f.TrackingApi.Requests.Where(r => r.Method == method && r.PathAndQuery.StartsWith(pathStart, StringComparison.Ordinal));

    private Task<SenderToken?> RowAsync(Guid accountId, bool activeOnly = true) =>
        _f.DbAsync(db => db.SenderTokens.AsNoTracking().OrderByDescending(t => t.CreatedAt)
            .FirstOrDefaultAsync(t => t.FactionPlanId == _planId && t.AccountId == accountId && (!activeOnly || t.RevokedAt == null)));

    private async Task<JsonElement> Json(HttpResponseMessage res, HttpStatusCode expected)
    {
        string text = await res.Content.ReadAsStringAsync();
        res.StatusCode.Should().Be(expected, text);
        // Nothing the browser is sent may hold a secret: every answer in this file goes through here.
        foreach (string secret in Secrets()) text.Should().NotContain(secret, "an answer to the browser must never carry a token");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    /// <summary>Every secret that could leak: each token Tracking made, and each session bearer the tests used.</summary>
    private IEnumerable<string> Secrets() => Tracking.All.Select(t => t.Secret).Append(Bearer(_owner)).Where(s => s.Length > 8);

    // ── Making it ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_sender_makes_the_token_in_their_session_and_it_is_stored_sealed()
    {
        JsonElement made = await Json(await _owner.Client.PostAsync(Route, null), HttpStatusCode.Created);

        FakeMinted token = Tracking.All.Should().ContainSingle().Subject;
        token.Scope.Should().Be("write");
        token.Name.Should().Be("BLUFOR Planning: Task Force Raven · OP: KESTREL RIDGE");
        made.GetProperty("state").GetString().Should().Be("ready");
        made.GetProperty("name").GetString().Should().Be(token.Name);
        made.GetProperty("hint").GetString().Should().Be(token.Hint);
        made.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("hasToken", "state", "name", "hint", "createdAt");

        // Tracking was asked with the SENDER'S SESSION: it refuses a token under /auth.
        SeenRequest post = Seen("POST", "/auth/tokens").Should().ContainSingle().Subject;
        post.Authorization.Should().Be($"Bearer {Bearer(_owner)}");

        // At rest: sealed, never the token as text.
        SenderToken row = (await RowAsync(_owner.Id))!;
        row.Cipher.Should().NotBeNullOrEmpty().And.NotContain(token.Secret).And.NotContain("bft_");
        row.TrackingTokenId.Should().Be(token.Id);
        (await _f.DbAsync(db => db.PlanActivities.Where(a => a.FactionPlanId == _planId).Select(a => a.Detail ?? "").ToListAsync()))
            .Should().NotContain(d => d.Contains(token.Secret), "the activity log names the token, never shows it");
        (await _f.DbAsync(db => db.PlanActivities.CountAsync(a => a.FactionPlanId == _planId && a.Action == "send.tokenMade"))).Should().Be(1, "control: the entry is there to search");

        // It opens, for this plan and this sender, and the job can have it.
        var protector = _f.Services.GetRequiredService<SenderTokenProtector>();
        protector.Open(_planId, _owner.Id, row.Cipher)!.Value.Bearer.Should().Be(token.Secret);
        using IServiceScope scope = _f.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<SenderTokenService>().OpenAsync(_planId, _owner.Id, default))!.Value.Bearer.Should().Be(token.Secret);
    }

    [Fact]
    public async Task A_sealed_token_does_not_open_for_another_plan_or_another_sender()
    {
        await Json(await _owner.Client.PostAsync(Route, null), HttpStatusCode.Created);
        string cipher = (await RowAsync(_owner.Id))!.Cipher;
        var protector = _f.Services.GetRequiredService<SenderTokenProtector>();

        protector.Open(_planId, _owner.Id, cipher).Should().NotBeNull("the control: the right plan and sender open it");
        protector.Open(Guid.NewGuid(), _owner.Id, cipher).Should().BeNull("another plan's row is noise");
        protector.Open(_planId, Guid.NewGuid(), cipher).Should().BeNull("another account's row is noise");
        protector.Open(_planId, _owner.Id, cipher[..^4] + "AAAA").Should().BeNull("a changed value does not open");
    }

    [Fact]
    public async Task A_second_call_makes_no_second_token()
    {
        await Json(await _owner.Client.PostAsync(Route, null), HttpStatusCode.Created);
        JsonElement again = await Json(await _owner.Client.PostAsync(Route, null), HttpStatusCode.OK);
        again.GetProperty("state").GetString().Should().Be("ready");
        Tracking.All.Should().ContainSingle("every token made counts against Tracking's 50");
        (await _f.DbAsync(db => db.SenderTokens.CountAsync(t => t.FactionPlanId == _planId))).Should().Be(1);
    }

    [Fact]
    public async Task The_status_says_whether_there_is_a_token_and_never_what_it_is()
    {
        JsonElement none = await Json(await _owner.Client.GetAsync(Route), HttpStatusCode.OK);
        (none.GetProperty("hasToken").GetBoolean(), none.GetProperty("state").GetString()).Should().Be((false, "none"));

        await Json(await _owner.Client.PostAsync(Route, null), HttpStatusCode.Created);
        JsonElement ready = await Json(await _owner.Client.GetAsync(Route), HttpStatusCode.OK);
        (ready.GetProperty("hasToken").GetBoolean(), ready.GetProperty("state").GetString()).Should().Be((true, "ready"));
        Tracking.All.Should().ContainSingle("control: there is a secret to leak");
    }

    [Fact]
    public async Task The_token_name_is_cut_to_Trackings_100_characters_without_failing()
    {
        SenderTokenService.TokenName("Task Force Raven", "OP: KESTREL RIDGE").Should().Be("BLUFOR Planning: Task Force Raven · OP: KESTREL RIDGE");
        string side = new('S', 120), game = new('E', 120);
        string name = SenderTokenService.TokenName(side, game);
        name.Length.Should().BeLessThanOrEqualTo(TrackingCaps.TokenNameMax);
        name.Should().StartWith("BLUFOR Planning: ").And.Contain(" · ").And.EndWith("…");
        SenderTokenService.TokenName("Raven", new string('E', 200)).Length.Should().BeLessThanOrEqualTo(TrackingCaps.TokenNameMax);

        // And through the API, the name Tracking got fits.
        await _f.DbAsync(async db =>
        {
            FactionPlan plan = await db.FactionPlans.SingleAsync(p => p.Id == _planId);
            plan.SideName = side; plan.EventName = game;
            await db.SaveChangesAsync();
            return 0;
        });
        await Json(await _owner.Client.PostAsync(Route, null), HttpStatusCode.Created);
        Tracking.All.Single().Name.Length.Should().BeLessThanOrEqualTo(100);
    }

    // ── Whose it is ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Each_sender_has_their_own_and_nobody_reads_or_revokes_another_senders()
    {
        Person coLeader = await _f.NewCoLeaderAsync(_planId);
        await Json(await _owner.Client.PostAsync(Route, null), HttpStatusCode.Created);

        // The co-leader has none of their own, even though the owner has one.
        JsonElement theirs = await Json(await coLeader.Client.GetAsync(Route), HttpStatusCode.OK);
        theirs.GetProperty("hasToken").GetBoolean().Should().BeFalse();

        await Json(await coLeader.Client.PostAsync(Route, null), HttpStatusCode.Created);
        Tracking.All.Should().HaveCount(2);
        FakeMinted ownersToken = Tracking.All.Single(t => t.Id == (RowAsync(_owner.Id).Result!).TrackingTokenId);
        FakeMinted coLeadersToken = Tracking.All.Single(t => t.Id == (RowAsync(coLeader.Id).Result!).TrackingTokenId);
        ownersToken.Id.Should().NotBe(coLeadersToken.Id);

        // The job gets each sender's own token.
        using IServiceScope scope = _f.Services.CreateScope();
        var tokens = scope.ServiceProvider.GetRequiredService<SenderTokenService>();
        (await tokens.OpenAsync(_planId, _owner.Id, default))!.Value.Bearer.Should().Be(ownersToken.Secret);
        (await tokens.OpenAsync(_planId, coLeader.Id, default))!.Value.Bearer.Should().Be(coLeadersToken.Secret);
        (await tokens.OpenAsync(_planId, Guid.NewGuid(), default)).Should().BeNull();

        // The co-leader revokes theirs: the owner's stays.
        await Json(await coLeader.Client.DeleteAsync(Route), HttpStatusCode.OK);
        coLeadersToken.RevokedAt.Should().NotBeNull();
        ownersToken.RevokedAt.Should().BeNull();
        (await RowAsync(coLeader.Id)).Should().BeNull();
        (await RowAsync(_owner.Id)).Should().NotBeNull();
        Seen("DELETE", "/auth/tokens/").Should().ContainSingle().Which.PathAndQuery.Should().EndWith(coLeadersToken.Id.ToString());
    }

    [Fact]
    public async Task A_player_and_a_stranger_are_refused_and_nothing_is_made()
    {
        (Person player, _) = await _f.NewPlayerAsync(_planId);
        Person stranger = await _f.PersonAsync();

        foreach ((Person who, HttpStatusCode expected) in new[] { (player, HttpStatusCode.Forbidden), (stranger, HttpStatusCode.NotFound) })
        {
            (await who.Client.GetAsync(Route)).StatusCode.Should().Be(expected);
            (await who.Client.PostAsync(Route, null)).StatusCode.Should().Be(expected);
            (await who.Client.DeleteAsync(Route)).StatusCode.Should().Be(expected);
        }
        Tracking.All.Should().BeEmpty();
        Seen("POST", "/auth/tokens").Should().BeEmpty();

        // Control: the owner is not refused.
        (await _owner.Client.PostAsync(Route, null)).StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task An_API_token_cannot_make_read_or_revoke_the_senders_token()
    {
        HttpClient bot = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Claude", scope: "write"));
        foreach (HttpResponseMessage res in new[] { await bot.GetAsync(Route), await bot.PostAsync(Route, null), await bot.DeleteAsync(Route) })
        {
            res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await res.ReasonAsync()).Should().Be("interactiveOnly");
        }
        Tracking.All.Should().BeEmpty();

        // Control: the same person in a session can.
        (await _owner.Client.PostAsync(Route, null)).StatusCode.Should().Be(HttpStatusCode.Created);
    }

    // ── Tracking's 50-token limit ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task At_the_fifty_token_limit_the_sender_gets_a_clear_error_and_nothing_is_made()
    {
        Tracking.Seed(50);
        HttpResponseMessage res = await _owner.Client.PostAsync(Route, null);
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.ReasonAsync()).Should().Be("trackingTokenLimit");
        string text = await res.Content.ReadAsStringAsync();
        text.Should().Contain("50 API tokens").And.Contain("Settings").And.Contain("revoke");

        Seen("POST", "/auth/tokens").Should().BeEmpty("the list said it is full, so no create was sent");
        (await _f.DbAsync(db => db.SenderTokens.CountAsync(t => t.FactionPlanId == _planId))).Should().Be(0);
    }

    [Fact]
    public async Task The_limit_is_also_recognised_when_only_the_create_refuses()
    {
        Tracking.Seed(50);
        Tracking.HideTokensFromList = true;   // the pre-check sees nothing; Tracking's create answers its 400
        HttpResponseMessage res = await _owner.Client.PostAsync(Route, null);
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.ReasonAsync()).Should().Be("trackingTokenLimit");
        Seen("POST", "/auth/tokens").Should().ContainSingle();
        (await _f.DbAsync(db => db.SenderTokens.CountAsync(t => t.FactionPlanId == _planId))).Should().Be(0);
    }

    [Fact]
    public async Task One_token_under_the_limit_still_works()
    {
        Tracking.Seed(49);
        (await _owner.Client.PostAsync(Route, null)).StatusCode.Should().Be(HttpStatusCode.Created);
        Tracking.Active.Should().HaveCount(50);
    }

    // ── When Tracking or the keys are not there ──────────────────────────────────────────────────

    [Fact]
    public async Task When_Tracking_cannot_be_reached_nothing_is_stored()
    {
        _f.TrackingApi.Drop = true;
        (await _owner.Client.PostAsync(Route, null)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        _f.TrackingApi.Drop = false;
        (await _f.DbAsync(db => db.SenderTokens.CountAsync(t => t.FactionPlanId == _planId))).Should().Be(0);
        Tracking.All.Should().BeEmpty();
    }

    [Fact]
    public async Task An_expired_session_is_told_to_sign_in_again()
    {
        Tracking.SessionExpired = true;
        HttpResponseMessage res = await _owner.Client.PostAsync(Route, null);
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await res.ReasonAsync()).Should().Be("trackingSessionExpired");
        (await _f.DbAsync(db => db.SenderTokens.CountAsync(t => t.FactionPlanId == _planId))).Should().Be(0);
    }

    [Fact]
    public async Task A_token_that_cannot_be_opened_is_replaced_and_the_old_one_is_revoked_by_its_id()
    {
        await Json(await _owner.Client.PostAsync(Route, null), HttpStatusCode.Created);
        FakeMinted old = Tracking.All.Single();
        await _f.DbAsync(async db =>
        {
            SenderToken row = await db.SenderTokens.SingleAsync(t => t.FactionPlanId == _planId);
            row.Cipher = "CfDJ8-this-is-not-a-sealed-token";   // as if the key ring had been lost
            await db.SaveChangesAsync();
            return 0;
        });

        JsonElement status = await Json(await _owner.Client.GetAsync(Route), HttpStatusCode.OK);
        status.GetProperty("state").GetString().Should().Be("lost");
        using (IServiceScope scope = _f.Services.CreateScope())
            (await scope.ServiceProvider.GetRequiredService<SenderTokenService>().OpenAsync(_planId, _owner.Id, default)).Should().BeNull();

        await Json(await _owner.Client.PostAsync(Route, null), HttpStatusCode.Created);
        old.RevokedAt.Should().NotBeNull("the unreadable token is revoked by its id; the secret is not needed");
        Tracking.Active.Should().ContainSingle().Which.Id.Should().NotBe(old.Id);
        (await _f.DbAsync(db => db.SenderTokens.CountAsync(t => t.FactionPlanId == _planId && t.RevokedAt == null))).Should().Be(1);
        (await RowAsync(_owner.Id, activeOnly: false))!.Should().NotBeNull();
    }

    [Fact]
    public async Task Two_makes_at_once_leave_one_token_and_no_surplus_in_Tracking()
    {
        // While Tracking makes this sender's token, the same sender's other request stores one first.
        Tracking.DuringMint = async () =>
        {
            Tracking.DuringMint = null;
            await _f.DbAsync(async db =>
            {
                db.SenderTokens.Add(new SenderToken { FactionPlanId = _planId, AccountId = _owner.Id, TrackingTokenId = Guid.NewGuid(), Name = "the other request", Hint = "xxxx", Cipher = "x", CreatedAt = DateTimeOffset.UtcNow });
                await db.SaveChangesAsync();
                return 0;
            });
        };

        JsonElement res = await Json(await _owner.Client.PostAsync(Route, null), HttpStatusCode.Created);
        (await _f.DbAsync(db => db.SenderTokens.CountAsync(t => t.FactionPlanId == _planId && t.RevokedAt == null))).Should().Be(1, "one live token for each sender and plan");
        (await RowAsync(_owner.Id))!.Name.Should().Be("the other request");
        Tracking.All.Should().ContainSingle();
        Tracking.All.Single().RevokedAt.Should().NotBeNull("the token this request made is surplus and is revoked at once");
        res.GetProperty("name").GetString().Should().Be("the other request");
    }

    // ── Revoking later ───────────────────────────────────────────────────────────────────────────

    private async Task QueueAsync(string reason)
    {
        using IServiceScope scope = _f.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<SenderTokenService>().QueueRevokeAsync(_planId, reason, default);
    }

    [Fact]
    public async Task Revocation_is_queued_and_done_at_the_senders_next_sign_in()
    {
        await Json(await _owner.Client.PostAsync(Route, null), HttpStatusCode.Created);
        FakeMinted token = Tracking.All.Single();

        await QueueAsync(SenderTokenService.ReasonGameEnded);

        // Queued: not revoked, and no longer usable by the job.
        SenderToken queued = (await RowAsync(_owner.Id))!;
        (queued.RevokeRequestedAt, queued.RevokedAt, queued.RevokeReason).Should().Match<(DateTimeOffset?, DateTimeOffset?, string?)>(x => x.Item1 != null && x.Item2 == null && x.Item3 == "gameEnded");
        token.RevokedAt.Should().BeNull("nobody is signed in, and Tracking will not take a revoke from a token");
        Seen("DELETE", "/auth/tokens/").Should().BeEmpty();
        using (IServiceScope scope = _f.Services.CreateScope())
            (await scope.ServiceProvider.GetRequiredService<SenderTokenService>().OpenAsync(_planId, _owner.Id, default)).Should().BeNull();
        (await Json(await _owner.Client.GetAsync(Route), HttpStatusCode.OK)).GetProperty("state").GetString().Should().Be("revokePending");

        // Somebody else signing in does not revoke it: only the sender's own session can.
        Person other = await _f.NewCoLeaderAsync(_planId);
        (await other.Client.GetAsync("api/account")).EnsureSuccessStatusCode();
        Seen("DELETE", "/auth/tokens/").Should().BeEmpty();

        // The sender opens Planning: revoked, with their own session, and nothing sealed is kept.
        (await _owner.Client.GetAsync("api/account")).EnsureSuccessStatusCode();
        SeenRequest delete = Seen("DELETE", "/auth/tokens/").Should().ContainSingle().Subject;
        delete.PathAndQuery.Should().EndWith(token.Id.ToString());
        delete.Authorization.Should().Be($"Bearer {Bearer(_owner)}");
        token.RevokedAt.Should().NotBeNull();
        SenderToken done = (await RowAsync(_owner.Id, activeOnly: false))!;
        (done.RevokedAt != null, done.Cipher, done.RevokeReason).Should().Be((true, "", "gameEnded"));
        (await _f.DbAsync(db => db.PlanActivities.CountAsync(a => a.FactionPlanId == _planId && a.Action == "send.tokenRevoked"))).Should().Be(1);

        // And it is done once: the next load sends nothing.
        (await _owner.Client.GetAsync("api/account")).EnsureSuccessStatusCode();
        Seen("DELETE", "/auth/tokens/").Should().ContainSingle();
    }

    // ── The game ends on its own (#1273) ─────────────────────────────────────────────────────────

    /// <summary>Sets the plan's end facts, makes the sender's token, and returns Tracking's copy of it.</summary>
    private async Task<FakeMinted> TokenForPlanEndingAsync(DateOnly? endsOn, string? zone = null, PlanStatus? status = null)
    {
        await _f.DbAsync(async db =>
        {
            FactionPlan plan = await db.FactionPlans.SingleAsync(p => p.Id == _planId);
            plan.EndsOn = endsOn;
            plan.TimeZone = zone;
            if (status is { } st) plan.Status = st;
            await db.SaveChangesAsync();
            return 0;
        });
        await Json(await _owner.Client.PostAsync(Route, null), HttpStatusCode.Created);
        return Tracking.All.Single();
    }

    [Fact]
    public async Task A_game_whose_end_date_has_passed_loses_the_senders_token_at_their_next_sign_in()
    {
        // The fake clock reads 2026-12-05 18:00 UTC. The game ended on the 3rd and nobody withdrew the side.
        FakeMinted token = await TokenForPlanEndingAsync(new DateOnly(2026, 12, 3));
        token.RevokedAt.Should().BeNull();

        (await _owner.Client.GetAsync("api/account")).EnsureSuccessStatusCode();

        token.RevokedAt.Should().NotBeNull("an ended game must not keep a write token for the leader's whole Tracking account");
        SenderToken row = (await RowAsync(_owner.Id, activeOnly: false))!;
        (row.RevokedAt != null, row.Cipher, row.RevokeReason).Should().Be((true, "", "gameEnded"));
        Seen("DELETE", "/auth/tokens/").Single().Authorization.Should().Be($"Bearer {Bearer(_owner)}");
    }

    [Fact]
    public async Task A_side_marked_Ended_loses_the_senders_token_even_without_an_end_date()
    {
        FakeMinted token = await TokenForPlanEndingAsync(null, status: PlanStatus.Ended);
        (await _owner.Client.GetAsync("api/account")).EnsureSuccessStatusCode();
        token.RevokedAt.Should().NotBeNull();
    }

    [Theory]
    [InlineData("2026-12-05", null)]                       // the end day itself is still a game day
    [InlineData("2026-12-20", null)]                       // later
    [InlineData(null, null)]                               // no end date
    public async Task A_game_that_has_not_ended_keeps_its_token_when_the_sender_signs_in(string? endsOn, string? zone)
    {
        FakeMinted token = await TokenForPlanEndingAsync(endsOn is null ? null : DateOnly.Parse(endsOn), zone);
        (await _owner.Client.GetAsync("api/account")).EnsureSuccessStatusCode();
        token.RevokedAt.Should().BeNull();
        (await RowAsync(_owner.Id))!.RevokeRequestedAt.Should().BeNull();
    }

    [Theory]
    [InlineData("Pacific/Kiritimati", true)]    // UTC+14: 2026-12-05 18:00 UTC is already the 6th there
    [InlineData("Pacific/Honolulu", false)]     // UTC-10: still the 5th, the end day
    public async Task The_end_date_is_read_in_the_plans_own_time_zone(string zone, bool revoked)
    {
        FakeMinted token = await TokenForPlanEndingAsync(new DateOnly(2026, 12, 5), zone);
        (await _owner.Client.GetAsync("api/account")).EnsureSuccessStatusCode();
        (token.RevokedAt != null).Should().Be(revoked);
    }

    [Fact]
    public async Task Only_the_senders_own_ended_token_is_revoked_when_somebody_else_signs_in()
    {
        FakeMinted token = await TokenForPlanEndingAsync(new DateOnly(2026, 12, 3));
        Person other = await _f.NewCoLeaderAsync(_planId);
        (await other.Client.GetAsync("api/account")).EnsureSuccessStatusCode();
        token.RevokedAt.Should().BeNull("only the sender's own session can revoke their token");
        (await RowAsync(_owner.Id))!.RevokeRequestedAt.Should().BeNull("another account's sign-in must not queue it either");
    }

    [Fact]
    public async Task A_failed_revoke_stays_queued_and_is_tried_again_and_never_breaks_the_page()
    {
        await Json(await _owner.Client.PostAsync(Route, null), HttpStatusCode.Created);
        FakeMinted token = Tracking.All.Single();
        await QueueAsync(SenderTokenService.ReasonGameEnded);

        _f.TrackingApi.Drop = true;
        (await _owner.Client.GetAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.OK);
        _f.TrackingApi.Drop = false;
        token.RevokedAt.Should().BeNull();

        Tracking.SessionExpired = true;
        (await _owner.Client.GetAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.OK);
        Tracking.SessionExpired = false;
        token.RevokedAt.Should().BeNull();
        (await RowAsync(_owner.Id))!.RevokedAt.Should().BeNull("a failure keeps the row queued");

        (await _owner.Client.GetAsync("api/account")).EnsureSuccessStatusCode();
        token.RevokedAt.Should().NotBeNull("the next sign-in tries again");
    }

    [Fact]
    public async Task A_token_Tracking_no_longer_has_counts_as_revoked()
    {
        await Json(await _owner.Client.PostAsync(Route, null), HttpStatusCode.Created);
        await QueueAsync(SenderTokenService.ReasonGameEnded);
        // The sender already revoked it in Tracking's Settings: Tracking answers 404 for the id.
        Tracking.All.Single().RevokedAt = DateTimeOffset.UtcNow;
        Tracking.Limit = 50;
        _f.TrackingApi.Tokens = new FakeTrackingTokens();   // a Tracking that has forgotten the token entirely

        (await _owner.Client.GetAsync("api/account")).EnsureSuccessStatusCode();
        (await RowAsync(_owner.Id, activeOnly: false))!.RevokedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Handing_the_side_over_queues_the_old_owners_token_and_leaves_the_new_owners_alone()
    {
        Person coLeader = await _f.NewCoLeaderAsync(_planId);
        await Json(await _owner.Client.PostAsync(Route, null), HttpStatusCode.Created);
        await Json(await coLeader.Client.PostAsync(Route, null), HttpStatusCode.Created);

        (await _owner.Client.PostAsync($"api/plans/{_planId}/staff/{coLeader.Id}/ownership", null)).EnsureSuccessStatusCode();

        SenderToken oldOwner = (await RowAsync(_owner.Id))!;
        (oldOwner.RevokeRequestedAt != null, oldOwner.RevokeReason).Should().Be((true, "ownerChanged"));
        (await RowAsync(coLeader.Id))!.RevokeRequestedAt.Should().BeNull("the new owner's own token is the one the send moves to");
    }

    [Fact]
    public async Task A_takeover_after_72_hours_queues_the_old_owners_token()
    {
        Person coLeader = await _f.NewCoLeaderAsync(_planId);
        await _f.ConfirmEmailAsync(coLeader.Client, coLeader.Email);
        await Json(await _owner.Client.PostAsync(Route, null), HttpStatusCode.Created);

        (await coLeader.Client.PostAsync($"api/plans/{_planId}/staff/takeover", null)).EnsureSuccessStatusCode();
        (await RowAsync(_owner.Id))!.RevokeRequestedAt.Should().BeNull("the owner has not been silent for 72 hours yet");

        _f.Clock.Advance(TimeSpan.FromHours(73));
        (await coLeader.Client.GetAsync($"api/plans/{_planId}/staff/takeover")).EnsureSuccessStatusCode();

        SenderToken oldOwner = (await RowAsync(_owner.Id))!;
        (oldOwner.RevokeRequestedAt != null, oldOwner.RevokeReason).Should().Be((true, "ownerChanged"));
    }

    [Fact]
    public async Task Removing_a_co_leader_queues_their_token()
    {
        Person coLeader = await _f.NewCoLeaderAsync(_planId);
        await Json(await coLeader.Client.PostAsync(Route, null), HttpStatusCode.Created);

        (await _owner.Client.DeleteAsync($"api/plans/{_planId}/staff/{coLeader.Id}")).EnsureSuccessStatusCode();

        SenderToken row = (await RowAsync(coLeader.Id))!;
        (row.RevokeRequestedAt != null, row.RevokeReason).Should().Be((true, "staffRemoved"));
    }

    // ── Never logged ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task No_log_line_holds_a_token_or_a_session_bearer_through_every_path()
    {
        Person coLeader = await _f.NewCoLeaderAsync(_planId);

        await Json(await _owner.Client.PostAsync(Route, null), HttpStatusCode.Created);       // make
        await Json(await _owner.Client.PostAsync(Route, null), HttpStatusCode.OK);            // again
        await Json(await _owner.Client.GetAsync(Route), HttpStatusCode.OK);                   // status
        await Json(await coLeader.Client.PostAsync(Route, null), HttpStatusCode.Created);

        _f.TrackingApi.Drop = true; await _owner.Client.PostAsync(Route, null); await coLeader.Client.DeleteAsync(Route); _f.TrackingApi.Drop = false;   // Tracking down
        Tracking.SessionExpired = true; await _owner.Client.DeleteAsync(Route); Tracking.SessionExpired = false;                                          // session out
        await _f.DbAsync(async db => { (await db.SenderTokens.FirstAsync(t => t.FactionPlanId == _planId && t.AccountId == _owner.Id)).Cipher = "garbage"; await db.SaveChangesAsync(); return 0; });
        using (IServiceScope scope = _f.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<SenderTokenService>().OpenAsync(_planId, _owner.Id, default);                                  // unreadable
        await QueueAsync(SenderTokenService.ReasonGameEnded);
        _f.TrackingApi.Drop = true; await _owner.Client.GetAsync("api/account"); _f.TrackingApi.Drop = false;                                             // revoke fails
        await _owner.Client.GetAsync("api/account"); await coLeader.Client.GetAsync("api/account");                                                      // revoke works
        Tracking.Seed(50); await _owner.Client.PostAsync(Route, null);                                                                                    // the limit

        string[] lines = [.. _f.Logs.Lines];
        lines.Should().HaveCountGreaterThan(20, "the control: the capture sees the host's log");
        lines.Should().Contain(l => l.Contains("stays queued") || l.Contains("could not be opened"), "the control: it sees THIS service's own warnings");
        Tracking.All.Count.Should().BeGreaterThanOrEqualTo(2);
        foreach (string secret in Secrets().Append(Bearer(coLeader)))
            lines.Should().NotContain(l => l.Contains(secret), "no log line may hold a token or a bearer");
        lines.Should().NotContain(l => l.Contains("bft_"));
    }

    // ── Keys ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Where_keys_must_be_persisted_and_are_not_the_token_is_refused_not_stored()
    {
        using var strict = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["DataProtection:RequirePersistentKeys"] = "true" });
        (Person owner, Guid planId) = await strict.NewPlanAsync();
        HttpResponseMessage res = await owner.Client.PostAsync($"api/plans/{planId}/send/token", null);
        res.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await res.ReasonAsync()).Should().Be("keysNotPersisted");
        strict.TrackingApi.Tokens!.All.Should().BeEmpty("nothing is made in Tracking either");
        (await strict.DbAsync(db => db.SenderTokens.CountAsync(t => t.FactionPlanId == planId))).Should().Be(0);

        // Control: with a key folder, the same deployment makes the token.
        string keys = Path.Combine(Path.GetTempPath(), "planning-test-keys-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var ok = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["DataProtection:RequirePersistentKeys"] = "true", ["DataProtection:KeysPath"] = keys });
            (Person o2, Guid p2) = await ok.NewPlanAsync();
            (await o2.Client.PostAsync($"api/plans/{p2}/send/token", null)).StatusCode.Should().Be(HttpStatusCode.Created);
        }
        finally { if (Directory.Exists(keys)) Directory.Delete(keys, true); }
    }

    // ── Health reports the key ring (#1267, M1c review B1) ───────────────────────────────────────
    // Production had no key folder, so nobody could send, and the release still went green. The health
    // check is what publish.sh waits on, so it must go red for each way the ring can be unusable.

    private static async Task<(HttpStatusCode Code, string? Keys)> HealthAsync(PlanningApiFactory f)
    {
        HttpResponseMessage res = await f.ClientWith(null).GetAsync("api/health");
        System.Text.Json.JsonElement body = await res.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        return (res.StatusCode, body.GetProperty("keys").GetString());
    }

    [Fact]
    public async Task Health_is_red_when_production_requires_keys_and_there_is_no_folder()
    {
        using var strict = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["DataProtection:RequirePersistentKeys"] = "true" });
        (HttpStatusCode code, string? keys) = await HealthAsync(strict);
        keys.Should().Be("notPersisted");
        code.Should().Be(HttpStatusCode.ServiceUnavailable, "publish.sh must roll back a release that cannot seal a token");
    }

    [Fact]
    public async Task Health_is_green_with_a_writable_key_folder_and_red_when_the_folder_cannot_be_written()
    {
        string keys = Path.Combine(Path.GetTempPath(), "planning-test-keys-" + Guid.NewGuid().ToString("N"));
        string blocker = Path.Combine(Path.GetTempPath(), "planning-test-keyblock-" + Guid.NewGuid().ToString("N"));
        try
        {
            // Control first: the same deployment with a folder is healthy, so the red below is the folder.
            using (var ok = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["DataProtection:RequirePersistentKeys"] = "true", ["DataProtection:KeysPath"] = keys }))
            {
                (HttpStatusCode code, string? state) = await HealthAsync(ok);
                state.Should().Be("ok");
                code.Should().Be(HttpStatusCode.OK);
                Directory.GetFiles(keys, ".probe-*").Should().BeEmpty("the probe cleans up after itself");
            }

            // A folder that cannot be made: its parent is a file. This is the shape of a volume the container's user cannot write.
            File.WriteAllText(blocker, "not a folder");
            using var bad = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["DataProtection:RequirePersistentKeys"] = "true", ["DataProtection:KeysPath"] = Path.Combine(blocker, "keys") });
            (HttpStatusCode badCode, string? badState) = await HealthAsync(bad);
            badState.Should().Be("notWritable");
            badCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        }
        finally
        {
            if (Directory.Exists(keys)) Directory.Delete(keys, true);
            if (File.Exists(blocker)) File.Delete(blocker);
        }
    }

    [Fact]
    public async Task Health_stays_green_in_development_where_keys_are_not_required()
    {
        using var dev = new PlanningApiFactory(pg.ConnectionString);
        (HttpStatusCode code, string? keys) = await HealthAsync(dev);
        keys.Should().Be("memory");
        code.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_token_sealed_by_one_server_opens_after_a_restart_because_the_keys_are_on_disk()
    {
        string keys = Path.Combine(Path.GetTempPath(), "planning-test-keys-" + Guid.NewGuid().ToString("N"));
        string otherKeys = Path.Combine(Path.GetTempPath(), "planning-test-keys-" + Guid.NewGuid().ToString("N"));
        try
        {
            Guid plan = Guid.NewGuid(), account = Guid.NewGuid();
            string cipher;
            await using (var first = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["DataProtection:KeysPath"] = keys }))
            {
                _ = first.Services;
                cipher = first.Services.GetRequiredService<SenderTokenProtector>().Seal(plan, account, new TrackingToken("bft_sealed-before-the-restart"));
            }

            Directory.EnumerateFiles(keys, "key-*.xml").Should().NotBeEmpty("the key ring is on disk, not in memory");
            File.ReadAllText(Directory.EnumerateFiles(keys, "key-*.xml").First()).Should().NotContain("bft_");

            await using (var second = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["DataProtection:KeysPath"] = keys }))
                second.Services.GetRequiredService<SenderTokenProtector>().Open(plan, account, cipher)!.Value.Bearer.Should().Be("bft_sealed-before-the-restart");

            // A server with a different key folder cannot read it: this is encryption, not encoding.
            await using var stranger = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["DataProtection:KeysPath"] = otherKeys });
            stranger.Services.GetRequiredService<SenderTokenProtector>().Open(plan, account, cipher).Should().BeNull();
        }
        finally
        {
            foreach (string d in new[] { keys, otherKeys }) if (Directory.Exists(d)) Directory.Delete(d, true);
        }
    }
}
