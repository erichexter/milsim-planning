using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Email;
using MilsimPlanning.Api.Send;
using MilsimPlanning.Api.Tests.Core;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// Planning's player email after the send, the per-player resend and the walk-up code (#1055).
///
/// <para>THE QUESTIONS. Does nobody get mail until every part has arrived? Does each player on the side
/// get exactly one mail, and nobody else (not the sender, not a place with no address, not a waitlisted
/// person)? Does the walk-up code have the right kind, size and expiry, and exist once however often the
/// part runs? Does a retry mail only the people who were missed? Does a resend reach one person, at most
/// once a minute, and only for a leader?</para>
/// </summary>
public class SendEmailTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private const string Subject = "is in BLUFOR Tracking";
    private PlanningApiFactory _f = null!;
    private FakeTrackingGame _game = null!;
    private Person _owner = null!;
    private Guid _planId;
    private ReadySide _side = null!;

    public async Task InitializeAsync()
    {
        (_f, _game, _owner, _planId, _side) = await NewAsync(null);
    }

    public async Task DisposeAsync() => await SendFixture.DisposeSettledAsync(_f);

    private async Task<(PlanningApiFactory F, FakeTrackingGame G, Person Owner, Guid Plan, ReadySide Side)> NewAsync(Dictionary<string, string?>? extra)
    {
        var cfg = new Dictionary<string, string?> { ["Send:Enabled"] = "true" };
        if (extra is not null) foreach (var kv in extra) cfg[kv.Key] = kv.Value;
        var f = new PlanningApiFactory(pg.ConnectionString, cfg);
        var g = new FakeTrackingGame();
        f.TrackingApi.Game = g;
        (Person owner, Guid plan) = await f.NewPlanAsync();
        g.OwnerEmail = owner.Email.ToLowerInvariant();
        ReadySide side = await SendFixture.ReadyAsync(f, owner, plan);
        // We mail confirmed players only (M1c review M7). The ready side leaves these three unconfirmed, as an import does.
        foreach (string e in Expected) await SendFixture.ConfirmRowAsync(f, plan, e);
        return (f, g, owner, plan, side);
    }

    private string Route(string path = "") => $"api/plans/{_planId}/send{path}";

    private async Task StartAsync()
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(Route(), new { });
        res.StatusCode.Should().Be(HttpStatusCode.Accepted, await res.Content.ReadAsStringAsync());
    }

    private async Task<JsonElement> WaitAsync(params string[] states)
    {
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            HttpResponseMessage res = await _owner.Client.GetAsync(Route());
            if (res.StatusCode == HttpStatusCode.OK)
            {
                JsonElement job = await res.JsonAsync();
                if (states.Contains(job.GetProperty("state").GetString())) return job;
                if (DateTime.UtcNow > until) throw new TimeoutException(job.ToString());
            }
            await Task.Delay(100);
        }
    }

    private List<OutgoingEmail> PlayerMails(PlanningApiFactory? f = null) => (f ?? _f).Email.Sent.Where(m => m.Subject.Contains(Subject)).ToList();

    private Task<Guid> RowOf(string email) => _f.DbAsync(db => db.EventPlayers.Where(p => p.FactionPlanId == _planId && p.Email == email).Select(p => p.Id).SingleAsync());

    private static readonly string[] Expected = ["sam@example.com", "kai@example.com", "larry@example.com"];

    // ── Who gets mail, and what it says ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Each_player_who_was_sent_gets_one_mail_with_both_store_links_and_the_sign_in_address()
    {
        await StartAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");

        // Dana is confirmed with her own address; the three others are rostered. The sender, a place with no
        // address and a waitlisted person get nothing. A count first: an empty list would pass every check below.
        string dana = _side.Dana.Email.ToLowerInvariant();
        List<OutgoingEmail> mails = PlayerMails();
        mails.Should().HaveCount(4, "dana + sam + kai + larry");
        mails.Select(m => m.To.ToLowerInvariant()).Should().BeEquivalentTo([dana, .. Expected]);
        mails.Select(m => m.To).Should().OnlyHaveUniqueItems("one mail for each player");
        mails.Should().NotContain(m => m.To.Equals(_owner.Email, StringComparison.OrdinalIgnoreCase), "the sender owns the game");
        mails.Should().NotContain(m => m.To == "w@example.com", "a waitlisted person is not in Tracking");

        foreach (OutgoingEmail m in mails)
        {
            m.Subject.Should().Contain("Raven is in BLUFOR Tracking");
            m.Text.Should().Contain("https://apps.example.invalid/blufor").And.Contain("https://play.example.invalid/blufor");
            m.Html.Should().Contain("https://apps.example.invalid/blufor").And.Contain("https://play.example.invalid/blufor");
            m.Text.Should().Contain(m.To, "it names the address to sign in with");
            m.Text.Should().Contain("Saturday December 12, 09:00");
            m.Text.Should().NotContain("Leaders cache", "map content never goes in this mail");
        }
        (await _f.DbAsync(db => db.SendEmails.CountAsync(x => x.FactionPlanId == _planId && x.SentAt != null))).Should().Be(4);
        (await _f.DbAsync(db => db.MapPois.CountAsync(p => p.FactionPlanId == _planId && p.LeadersOnly))).Should().BeGreaterThan(0, "the leaders-only point exists, so its absence from the mail means something");
    }

    [Fact]
    public async Task Nobody_is_emailed_and_no_code_is_made_while_a_part_is_missing_and_they_are_emailed_once_it_arrives()
    {
        _game.Inject("POST pois", 0, Fault.DropBefore);
        await StartAsync();
        JsonElement stopped = await WaitAsync("stopped", "done");
        stopped.GetProperty("state").GetString().Should().Be("stopped");

        PlayerMails().Should().BeEmpty("a part did not arrive");
        _game.JoinCodes(_game.GameIds().Single()).Should().BeEmpty();
        (await _f.DbAsync(db => db.SendEmails.CountAsync(x => x.FactionPlanId == _planId))).Should().Be(0);

        _game.ClearFaults();
        (await _f.DbAsync(db => db.SendSteps.Where(s => s.Key == "emails" && s.SendJob.FactionPlanId == _planId).Select(s => s.State).SingleAsync())).Should().Be(SendStepState.Pending);
        (await _owner.Client.PostAsync(Route("/retry"), null)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        PlayerMails().Should().HaveCount(4);
    }

    // ── The walk-up code ────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task One_invite_code_is_made_as_the_owner_with_roster_plus_ten_percent_until_start_plus_24_hours()
    {
        await StartAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");

        var codes = _game.JoinCodes(_game.GameIds().Single());
        codes.Should().ContainSingle();
        codes[0].Kind.Should().Be("invite");
        // The side has 6 places on it (the sender, four players and a place with no address): 6 + 10% = 6.6, rounded up.
        codes[0].MaxUses.Should().Be(7);
        codes[0].ExpiresAt.Should().Be(new DateTimeOffset(2026, 12, 13, 15, 0, 0, TimeSpan.Zero), "the game's start, 24 hours on");

        // As the owner: the call carries the sender's own Tracking token, not a service key.
        SeenRequest call = _f.TrackingApi.Requests.Single(r => r.Method == "POST" && r.PathAndQuery.EndsWith("/join-codes"));
        call.Authorization.Should().NotBeNullOrEmpty();
        JsonElement body = JsonDocument.Parse(call.Body!).RootElement;
        body.GetProperty("kind").GetString().Should().Be("invite");
        body.GetProperty("maxUses").GetInt32().Should().Be(7);

        SendJob job = await _f.DbAsync(db => db.SendJobs.SingleAsync(j => j.FactionPlanId == _planId));
        job.JoinCodeId.Should().Be(codes[0].Id);
        job.JoinCodeUses.Should().Be(7);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(100, 110)]
    [InlineData(272, 300)]
    [InlineData(273, 300)]
    [InlineData(5000, 300)]
    public void The_code_size_is_roster_plus_ten_percent_between_one_and_three_hundred(int roster, int uses) =>
        SendCheckService.WalkUpUses(roster).Should().Be(uses);

    // ── A retry mails only the people who were missed ───────────────────────────────────────────

    [Fact]
    public async Task A_retry_after_one_mail_was_refused_mails_only_that_person_and_makes_no_second_code()
    {
        _f.Email.FailTo.Add("kai@example.com");
        await StartAsync();
        JsonElement stopped = await WaitAsync("stopped", "done");
        stopped.GetProperty("state").GetString().Should().Be("stopped");
        stopped.GetProperty("error").GetString().Should().Contain("1 email did not go out (3 did)");
        stopped.GetProperty("emailed").GetInt32().Should().Be(3, "G04 says how many were told, not that nobody was (#1274)");

        PlayerMails().Should().HaveCount(3);
        Guid kai = await RowOf("kai@example.com");
        SendEmail row = await _f.DbAsync(db => db.SendEmails.SingleAsync(x => x.EventPlayerId == kai));
        row.SentAt.Should().BeNull();
        row.LastError.Should().Contain("refused");

        _f.Email.FailTo.Clear();
        (await _owner.Client.PostAsync(Route("/retry"), null)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");

        List<OutgoingEmail> mails = PlayerMails();
        mails.Should().HaveCount(4);
        mails.GroupBy(m => m.To).Should().OnlyContain(g => g.Count() == 1, "nobody is mailed twice by a retry");
        _game.JoinCodes(_game.GameIds().Single()).Should().ContainSingle("the retry reuses the code it made");
        (await _f.DbAsync(db => db.SendEmails.SingleAsync(x => x.EventPlayerId == kai))).SentAt.Should().NotBeNull();
    }

    /// <summary>
    /// #1274: with no links the check used to say canSend, the send built the whole game, and the last part
    /// stopped. Now the check refuses first, so no game, no code and no mail exist. (The part keeps its own
    /// guard for a link that goes away after the start; a test cannot change the settings mid-run.)
    /// </summary>
    [Fact]
    public async Task Without_the_store_links_the_send_is_refused_before_it_makes_a_game()
    {
        var (f, g, owner, plan, _) = await NewAsync(new() { ["Send:AppStoreUrl"] = "", ["Send:PlayStoreUrl"] = "" });
        try
        {
            JsonElement check = await (await owner.Client.GetAsync($"api/plans/{plan}/send/check")).JsonAsync();
            check.GetProperty("canSend").GetBoolean().Should().BeFalse();
            (await owner.Client.PostAsJsonAsync($"api/plans/{plan}/send", new { })).StatusCode.Should().Be(HttpStatusCode.Conflict);
            g.GameIds().Should().BeEmpty();
            PlayerMails(f).Should().BeEmpty();
        }
        finally { await SendFixture.DisposeSettledAsync(f); }
    }

    // ── M1c review M7: confirmed players only ───────────────────────────────────────────────────

    [Fact]
    public async Task A_person_whose_email_is_not_confirmed_is_in_the_game_but_gets_no_mail_and_a_confirmed_one_does()
    {
        // From a ticket export: an address, no account. They never asked for a BLUFOR mail.
        Guid ticket = await _f.AddRosterRowAsync(_planId, "ticket@example.com", "Tia Ticket", "TICKET");
        await StartAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");

        List<OutgoingEmail> mails = PlayerMails();
        mails.Should().HaveCount(4, "dana + the three confirmed players: the count shows the list is not empty");
        mails.Should().NotContain(m => m.To == "ticket@example.com", "an unconfirmed address gets no mail");
        mails.Should().Contain(m => m.To == "kai@example.com", "control: a confirmed player on the same send does get it");
        (await _f.DbAsync(db => db.SendEmails.CountAsync(x => x.EventPlayerId == ticket))).Should().Be(0, "no mail, so no row that says one was sent");

        // A resend cannot reach them either, and says why. The control is a confirmed player on the same route.
        _f.Clock.Advance(TimeSpan.FromMinutes(2));
        (await _owner.Client.PostAsync(Route($"/emails/{await RowOf("kai@example.com")}/resend"), null)).StatusCode.Should().Be(HttpStatusCode.OK);
        HttpResponseMessage refused = await _owner.Client.PostAsync(Route($"/emails/{ticket}/resend"), null);
        refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
        PlayerMails().Should().NotContain(m => m.To == "ticket@example.com");
    }

    [Fact]
    public async Task A_resend_to_a_person_who_was_sent_but_has_since_lost_the_confirmation_is_refused()
    {
        await StartAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        _f.Clock.Advance(TimeSpan.FromMinutes(2));
        Guid kai = await RowOf("kai@example.com");
        // Tracking reported another address, so the confirmation no longer holds (Account.IsEmailConfirmed).
        await _f.DbAsync(async db => { (await db.Accounts.SingleAsync(a => a.Id == db.EventPlayers.Single(p => p.Id == kai).AccountId)).EmailConfirmedFor = "other@example.com"; await db.SaveChangesAsync(); return 0; });
        int before = PlayerMails().Count;
        (await _owner.Client.PostAsync(Route($"/emails/{kai}/resend"), null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        PlayerMails().Should().HaveCount(before);
    }

    // ── Resend to one player ────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_leader_can_resend_to_one_player_once_a_minute_and_only_that_player_is_mailed()
    {
        await StartAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        Guid kai = await RowOf("kai@example.com");
        int before = PlayerMails().Count;
        string ResendRoute(Guid id) => Route($"/emails/{id}/resend");

        // Too soon after the send itself.
        HttpResponseMessage soon = await _owner.Client.PostAsync(ResendRoute(kai), null);
        soon.StatusCode.Should().Be((HttpStatusCode)429);
        PlayerMails().Should().HaveCount(before, "a refused resend sends nothing");

        _f.Clock.Advance(TimeSpan.FromSeconds(61));
        HttpResponseMessage ok = await _owner.Client.PostAsync(ResendRoute(kai), null);
        ok.StatusCode.Should().Be(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());
        List<OutgoingEmail> mails = PlayerMails();
        mails.Should().HaveCount(before + 1);
        mails.Count(m => m.To == "kai@example.com").Should().Be(2);
        mails.Where(m => m.To != "kai@example.com").GroupBy(m => m.To).Should().OnlyContain(g => g.Count() == 1, "nobody else was mailed again");

        // And a second press straight away is stopped again.
        (await _owner.Client.PostAsync(ResendRoute(kai), null)).StatusCode.Should().Be((HttpStatusCode)429);
    }

    [Fact]
    public async Task A_resend_is_refused_for_a_player_the_send_never_reached_for_a_stranger_and_before_the_send_is_done()
    {
        Guid kai = await RowOf("kai@example.com");
        string Resend(Guid id) => Route($"/emails/{id}/resend");
        (await _owner.Client.PostAsync(Resend(kai), null)).StatusCode.Should().Be(HttpStatusCode.Conflict, "nothing has been sent yet");

        await StartAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        _f.Clock.Advance(TimeSpan.FromMinutes(2));

        // Control: the owner can, on the same route, for the same player.
        (await _owner.Client.PostAsync(Resend(kai), null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Added after the send: not in Tracking, so the mail would send them nowhere.
        Guid late = await _f.AddRosterRowAsync(_planId, "late@example.com", "Late Joiner", "LATE");
        (await _owner.Client.PostAsync(Resend(late), null)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // A plain player on the side, and a stranger: neither may mail anybody.
        (await _side.Dana.Client.PostAsync(Resend(kai), null)).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        Person stranger = await _f.PersonAsync();
        (await stranger.Client.PostAsync(Resend(kai), null)).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        PlayerMails().Count(m => m.To == "kai@example.com").Should().Be(2, "the send and the owner's resend; the refused calls added none");
    }

    [Fact]
    public async Task A_resend_that_the_mail_service_refuses_says_so_and_keeps_the_reason()
    {
        await StartAsync();
        (await WaitAsync("done", "stopped")).GetProperty("state").GetString().Should().Be("done");
        _f.Clock.Advance(TimeSpan.FromMinutes(2));
        Guid kai = await RowOf("kai@example.com");
        _f.Email.Fail = true;
        HttpResponseMessage res = await _owner.Client.PostAsync(Route($"/emails/{kai}/resend"), null);
        res.StatusCode.Should().Be(HttpStatusCode.BadGateway);
        (await _f.DbAsync(db => db.SendEmails.SingleAsync(x => x.EventPlayerId == kai))).LastError.Should().NotBeNull();
    }
}
