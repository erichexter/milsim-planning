using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Core;

/// <summary>
/// M0 review M1: email codes had no daily bound, so brute force and code-spam were unlimited over time.
///
/// Five sends an hour and five tries per code is twenty-five guesses an hour, forever — about 600 a day,
/// which is roughly a one-in-1,667 chance per day of guessing a six-digit code, and about a two per cent
/// chance over a month. The same loop sends the victim up to 120 code emails a day, from the domain
/// Tracking uses for password resets.
///
/// The per-ADDRESS limits are the ones that matter. Tracking does not require a confirmed email, so an
/// attacker can register a victim's address there and guess Planning's codes for it; per-account limits
/// alone would let them make a fresh account whenever one locked.
/// </summary>
public class EmailCodeLimitTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        // The route's per-IP limiter (10 sends or tries per 10 minutes) is the OUTER guard and it fires
        // first, so with it at its default these tests measure that instead of the daily limits they are
        // about. Raised here so the thing under test is the thing being tested.
        //
        // The two guards do different jobs: the limiter slows a single caller down, the daily limits bind
        // the TOTAL per address and survive the caller changing address or account.
        _f = new PlanningApiFactory(pg.ConnectionString,
            new Dictionary<string, string?> { ["RateLimit:EmailCodePer10Minutes"] = "1000" });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private static async Task<string?> Reason(HttpResponseMessage res) =>
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString();

    /// <summary>Sends a code, stepping past the 60-second cooldown each time.</summary>
    private async Task<HttpResponseMessage> SendAsync(HttpClient c)
    {
        _f.Clock.Advance(TimeSpan.FromSeconds(61));
        return await c.PostAsync("api/account/email-confirmation", null);
    }

    private async Task<HttpResponseMessage> GuessAsync(HttpClient c, string wrong = "000000") =>
        await c.PostAsJsonAsync("api/account/email-confirmation/verify", new { code = wrong });

    [Fact]
    public async Task Only_five_codes_a_day_are_sent()
    {
        (_, _, HttpClient c, _) = await _f.NewUserAsync();

        for (int i = 1; i <= 5; i++)
        {
            // The hourly cap is also 5, so step an hour between sends to isolate the DAILY cap.
            _f.Clock.Advance(TimeSpan.FromMinutes(61));
            (await SendAsync(c)).StatusCode.Should().Be(HttpStatusCode.OK, $"send {i} is within the day's five");
        }

        _f.Clock.Advance(TimeSpan.FromMinutes(61));
        HttpResponseMessage sixth = await SendAsync(c);

        sixth.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await Reason(sixth)).Should().Be("tooManyCodesToday");
    }

    [Fact]
    public async Task A_day_later_codes_are_sent_again()
    {
        // The counter-check: a cap that never lifts would lock a real leader out for good.
        (_, _, HttpClient c, _) = await _f.NewUserAsync();

        for (int i = 0; i < 5; i++)
        {
            _f.Clock.Advance(TimeSpan.FromMinutes(61));
            (await SendAsync(c)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        _f.Clock.Advance(TimeSpan.FromHours(25));

        (await SendAsync(c)).StatusCode.Should().Be(HttpStatusCode.OK, "the day has passed");
    }

    [Fact]
    public async Task Ten_wrong_codes_in_a_day_lock_confirmation()
    {
        (_, _, HttpClient c, _) = await _f.NewUserAsync();

        // Five tries per code, so a second code is needed to reach ten.
        (await SendAsync(c)).StatusCode.Should().Be(HttpStatusCode.OK);
        for (int i = 0; i < 5; i++) await GuessAsync(c);

        _f.Clock.Advance(TimeSpan.FromMinutes(61));
        (await SendAsync(c)).StatusCode.Should().Be(HttpStatusCode.OK);
        for (int i = 0; i < 5; i++) await GuessAsync(c);

        HttpResponseMessage locked = await GuessAsync(c);
        locked.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await Reason(locked)).Should().Be("confirmationLocked");
    }

    [Fact]
    public async Task A_lock_cannot_be_cleared_by_asking_for_another_code()
    {
        // The obvious way round a verify-side lock.
        (_, _, HttpClient c, _) = await _f.NewUserAsync();

        (await SendAsync(c)).StatusCode.Should().Be(HttpStatusCode.OK);
        for (int i = 0; i < 5; i++) await GuessAsync(c);
        _f.Clock.Advance(TimeSpan.FromMinutes(61));
        (await SendAsync(c)).StatusCode.Should().Be(HttpStatusCode.OK);
        for (int i = 0; i < 5; i++) await GuessAsync(c);

        _f.Clock.Advance(TimeSpan.FromMinutes(61));
        HttpResponseMessage send = await SendAsync(c);

        send.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await Reason(send)).Should().Be("confirmationLocked");
    }

    [Fact]
    public async Task The_limit_follows_the_address_not_the_account()
    {
        // The attack the per-address counter exists for: when one account locks, make another. Both
        // accounts here hold the SAME address, which Tracking allows because it confirms nothing.
        const string shared = "victim@example.com";
        (_, _, HttpClient first, _) = await _f.NewUserAsync(shared);

        (await SendAsync(first)).StatusCode.Should().Be(HttpStatusCode.OK);
        for (int i = 0; i < 5; i++) await GuessAsync(first);
        _f.Clock.Advance(TimeSpan.FromMinutes(61));
        (await SendAsync(first)).StatusCode.Should().Be(HttpStatusCode.OK);
        for (int i = 0; i < 5; i++) await GuessAsync(first);

        // A brand-new account, same address. Its own counters are empty.
        (_, _, HttpClient second, _) = await _f.NewUserAsync(shared);

        HttpResponseMessage guess = await GuessAsync(second);
        guess.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await Reason(guess)).Should().Be("confirmationLocked");
    }

    [Fact]
    public async Task A_different_address_is_unaffected()
    {
        // The counter-check for the one above: the per-address lock must not become a global one.
        (_, _, HttpClient victim, _) = await _f.NewUserAsync("victim2@example.com");
        (await SendAsync(victim)).StatusCode.Should().Be(HttpStatusCode.OK);
        for (int i = 0; i < 5; i++) await GuessAsync(victim);
        _f.Clock.Advance(TimeSpan.FromMinutes(61));
        (await SendAsync(victim)).StatusCode.Should().Be(HttpStatusCode.OK);
        for (int i = 0; i < 5; i++) await GuessAsync(victim);

        (_, string other, HttpClient bystander, _) = await _f.NewUserAsync();

        (await SendAsync(bystander)).StatusCode.Should().Be(HttpStatusCode.OK, $"{other} did nothing wrong");
    }

    [Fact]
    public async Task A_code_still_expires_after_fifteen_minutes()
    {
        // Wolf's brief restates this, so it is pinned rather than assumed.
        (_, string email, HttpClient c, _) = await _f.NewUserAsync();
        (await SendAsync(c)).StatusCode.Should().Be(HttpStatusCode.OK);
        string code = _f.Email.LastCodeFor(email);

        _f.Clock.Advance(TimeSpan.FromMinutes(16));

        HttpResponseMessage late = await c.PostAsJsonAsync(
            "api/account/email-confirmation/verify", new { code });

        late.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Reason(late)).Should().Be("expired");
    }
}
