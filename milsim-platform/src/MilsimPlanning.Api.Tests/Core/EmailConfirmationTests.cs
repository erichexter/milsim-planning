using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Core;

/// <summary>Q18 / review 2 B2: Planning confirms every email with a 6-digit code before it can claim anything.</summary>
public class EmailConfirmationTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private static async Task<string?> Reason(HttpResponseMessage res) =>
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString();

    [Fact]
    public async Task The_code_goes_to_the_account_email_and_confirms_it()
    {
        (_, string email, HttpClient c, _) = await _f.NewUserAsync();
        HttpResponseMessage sent = await c.PostAsync("api/account/email-confirmation", null);
        sent.StatusCode.Should().Be(HttpStatusCode.OK);

        var mail = _f.Email.Sent.Last();
        mail.To.Should().Be(email);
        mail.Subject.Should().MatchRegex(@"^Your BLUFOR code: \d{3} \d{3}$");
        string code = _f.Email.LastCodeFor(email);

        HttpResponseMessage ok = await c.PostAsJsonAsync("api/account/email-confirmation/verify", new { code = $"{code[..3]} {code[3..]}" });
        ok.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("confirmed").GetBoolean().Should().BeTrue();
        (await c.GetFromJsonAsync<JsonElement>("api/account")).GetProperty("emailConfirmed").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task The_code_is_never_stored_in_plain_text()
    {
        (Guid id, string email, HttpClient c, _) = await _f.NewUserAsync();
        await c.PostAsync("api/account/email-confirmation", null);
        string code = _f.Email.LastCodeFor(email);
        string hash = await _f.DbAsync(db => db.EmailConfirmationCodes.Where(x => x.AccountId == id).Select(x => x.CodeHash).SingleAsync());
        hash.Should().NotContain(code).And.HaveLength(64);
    }

    [Fact]
    public async Task A_wrong_code_is_refused_and_five_wrong_tries_kill_the_code()
    {
        (_, string email, HttpClient c, _) = await _f.NewUserAsync();
        await c.PostAsync("api/account/email-confirmation", null);
        string code = _f.Email.LastCodeFor(email);
        string wrong = code == "000000" ? "111111" : "000000";

        for (int i = 0; i < 5; i++)
        {
            HttpResponseMessage bad = await c.PostAsJsonAsync("api/account/email-confirmation/verify", new { code = wrong });
            bad.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await Reason(bad)).Should().Be("wrongCode");
        }
        HttpResponseMessage locked = await c.PostAsJsonAsync("api/account/email-confirmation/verify", new { code });
        (await Reason(locked)).Should().Be("tooManyTries");
    }

    [Fact]
    public async Task A_code_expires_after_15_minutes()
    {
        (_, string email, HttpClient c, _) = await _f.NewUserAsync();
        await c.PostAsync("api/account/email-confirmation", null);
        string code = _f.Email.LastCodeFor(email);
        _f.Clock.Advance(TimeSpan.FromMinutes(15) + TimeSpan.FromSeconds(1));
        HttpResponseMessage res = await c.PostAsJsonAsync("api/account/email-confirmation/verify", new { code });
        (await Reason(res)).Should().Be("expired");
    }

    [Fact]
    public async Task Resending_waits_a_minute_and_a_new_code_retires_the_old_one()
    {
        (_, string email, HttpClient c, _) = await _f.NewUserAsync();
        await c.PostAsync("api/account/email-confirmation", null);
        string first = _f.Email.LastCodeFor(email);

        HttpResponseMessage soon = await c.PostAsync("api/account/email-confirmation", null);
        soon.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await Reason(soon)).Should().Be("tooSoon");
        soon.Headers.RetryAfter.Should().NotBeNull();

        _f.Clock.Advance(TimeSpan.FromSeconds(61));
        (await c.PostAsync("api/account/email-confirmation", null)).EnsureSuccessStatusCode();
        string second = _f.Email.LastCodeFor(email);
        if (first != second)
        {
            HttpResponseMessage old = await c.PostAsJsonAsync("api/account/email-confirmation/verify", new { code = first });
            (await Reason(old)).Should().Be("wrongCode");
        }
        (await c.PostAsJsonAsync("api/account/email-confirmation/verify", new { code = second })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task At_most_five_codes_an_hour()
    {
        (_, _, HttpClient c, _) = await _f.NewUserAsync();
        for (int i = 0; i < 5; i++)
        {
            (await c.PostAsync("api/account/email-confirmation", null)).EnsureSuccessStatusCode();
            _f.Clock.Advance(TimeSpan.FromSeconds(61));
        }
        HttpResponseMessage sixth = await c.PostAsync("api/account/email-confirmation", null);
        (await Reason(sixth)).Should().Be("tooManyCodes");
    }

    [Fact]
    public async Task An_AI_assistant_token_cannot_send_or_approve_its_own_confirmation()
    {
        (Guid id, string email, HttpClient c, _) = await _f.NewUserAsync();
        await c.PostAsync("api/account/email-confirmation", null);
        string code = _f.Email.LastCodeFor(email);

        HttpClient bot = _f.ClientWith(_f.Tracking.ApiToken(id, email));
        HttpResponseMessage send = await bot.PostAsync("api/account/email-confirmation", null);
        send.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Reason(send)).Should().Be("interactiveOnly");
        HttpResponseMessage verify = await bot.PostAsJsonAsync("api/account/email-confirmation/verify", new { code });
        verify.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Reason(verify)).Should().Be("interactiveOnly");

        (await c.GetFromJsonAsync<JsonElement>("api/account")).GetProperty("emailConfirmed").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task A_failed_send_reports_502_and_does_not_start_the_cooldown()
    {
        (_, _, HttpClient c, _) = await _f.NewUserAsync();
        _f.Email.Fail = true;
        try
        {
            HttpResponseMessage res = await c.PostAsync("api/account/email-confirmation", null);
            res.StatusCode.Should().Be(HttpStatusCode.BadGateway);
            (await Reason(res)).Should().Be("emailFailed");
        }
        finally { _f.Email.Fail = false; }
        (await c.PostAsync("api/account/email-confirmation", null)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Confirming_through_a_plans_link_claims_that_plans_row()
    {
        // P02b, "On BARON's list: you are in". The row is claimed because the person arrived through
        // THIS plan's recruiting link, not merely because the address matched (M0 review M2).
        (Guid owner, _, HttpClient ownerClient, _) = await _f.NewUserAsync();
        HttpResponseMessage created = await ownerClient.PostAsJsonAsync("api/plans", new { eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven" });
        Guid planId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        (Guid player, string email, HttpClient c, _) = await _f.NewUserAsync();
        Guid someoneElse = Guid.NewGuid();
        await _f.DbAsync(async db =>
        {
            db.EventPlayers.Add(new EventPlayer { FactionPlanId = planId, Email = email, Name = "Dana Ruiz" });
            await db.SaveChangesAsync();
            return 0;
        });

        await _f.ConfirmEmailAsync(c, email, planId);
        Guid? bound = await _f.DbAsync(db => db.EventPlayers.Where(p => p.FactionPlanId == planId && p.Email == email).Select(p => p.AccountId).SingleAsync());
        bound.Should().Be(player);
        owner.Should().NotBe(someoneElse);
    }

    [Fact]
    public async Task Codes_are_rate_limited_per_account_at_the_route_too()
    {
        await using var f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["RateLimit:EmailCodePer10Minutes"] = "3" });
        (_, _, HttpClient c, _) = await f.NewUserAsync();
        for (int i = 0; i < 3; i++) await c.PostAsJsonAsync("api/account/email-confirmation/verify", new { code = "123456" });
        HttpResponseMessage limited = await c.PostAsJsonAsync("api/account/email-confirmation/verify", new { code = "123456" });
        limited.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await Reason(limited)).Should().Be("rateLimited");
    }
}
