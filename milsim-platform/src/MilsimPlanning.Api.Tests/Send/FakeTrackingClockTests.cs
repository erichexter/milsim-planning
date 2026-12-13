using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// The fake Tracking reads the TEST clock, never the real one (#1392). Its walk-up rule (EventLifecycleEndpoints.cs:61-72) moves
/// a live invite code to a day after the new start, but never under an hour from now. It read <c>DateTimeOffset.UtcNow</c>, and
/// the fixture dates are fixed, so on 2026-12-13 the code counted as expired and two tests failed on master. Each case here
/// sets the clock and expects one answer; the real date must not change any of them.
/// </summary>
public class FakeTrackingClockTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);   // the code expires Dec 13 15:00

    private static DateTimeOffset MoveStart(DateTimeOffset clockAt, DateTimeOffset newStart)
    {
        var game = new FakeTrackingGame { Clock = new FakeTimeProvider(clockAt) };
        Guid id = game.AddOwnedGame("OP", Start);
        game.Handle("POST", $"/events/{id}/join-codes", """{"kind":"invite","maxUses":10}""").IsSuccessStatusCode.Should().BeTrue();
        game.JoinCodes(id).Single().ExpiresAt.Should().Be(Start.AddHours(24), "control: the code is made a day after the start");
        game.Handle("PUT", $"/events/{id}", $$"""{"startsAt":"{{newStart:O}}"}""").IsSuccessStatusCode.Should().BeTrue();
        return game.JoinCodes(id).Single().ExpiresAt;
    }

    [Fact]
    public void Before_the_fixture_dates_a_live_code_moves_to_a_day_after_the_new_start()
    {
        MoveStart(FakeTrackingApiServer.TestEpoch, Start.AddDays(7)).Should().Be(Start.AddDays(7).AddHours(24));
    }

    [Fact]
    public void An_hour_from_the_test_clock_is_the_floor()
    {
        // Live at 14:30 on Dec 13; the new start is earlier, so "a day after" is 10:00 and the floor (15:30) wins.
        DateTimeOffset clock = new(2026, 12, 13, 14, 30, 0, TimeSpan.Zero);
        MoveStart(clock, Start.AddHours(-5)).Should().Be(clock.AddHours(1));
    }

    [Fact]
    public void Long_after_the_fixture_dates_an_expired_code_does_not_move()
    {
        MoveStart(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero), Start.AddDays(7)).Should().Be(Start.AddHours(24));
    }

    [Fact]
    public void The_host_clock_reaches_the_fake_game_and_the_tokens_whenever_they_are_set()
    {
        var clock = new FakeTimeProvider(FakeTrackingApiServer.TestEpoch);
        var server = new FakeTrackingApiServer { Clock = clock, Tokens = new FakeTrackingTokens() };
        var game = new FakeTrackingGame();
        server.Game = game;                       // set after the clock, as every test class does
        game.Clock.Should().BeSameAs(clock);
        server.Tokens!.Clock.Should().BeSameAs(clock);
        var replaced = new FakeTrackingTokens();
        server.Tokens = replaced;                 // SenderTokenTests replaces the token store mid-test
        replaced.Clock.Should().BeSameAs(clock);
    }

    [Fact]
    public async Task The_factory_wires_its_own_clock()
    {
        await using var f = new PlanningApiFactory("Host=unused");
        var game = new FakeTrackingGame();
        f.TrackingApi.Game = game;
        game.Clock.Should().BeSameAs(f.Clock);
        f.TrackingApi.Tokens!.Clock.Should().BeSameAs(f.Clock);
    }
}
