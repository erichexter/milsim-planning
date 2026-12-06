using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Announcements;

/// <summary>
/// M0 review M2: announcements had no volume limit, only the global 300 requests a minute.
///
/// The abuse is quiet rather than loud. A spammer pastes a list of scraped addresses into a roster;
/// every person who later confirms with Planning for a perfectly good reason becomes a recipient the
/// spammer can then send free text to, unlimited, from the same sending domain BLUFOR Tracking uses for
/// password resets. The asset at risk is that domain's reputation, and it is shared with every plan.
/// </summary>
public class AnnouncementLimitTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?>
        {
            ["Announcements:MaxPerPlanPerDay"] = "3",
            ["Announcements:MaxRecipientsPerPlanPerDay"] = "5",
        });
        (_owner, _planId) = await _f.NewPlanAsync();
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private string P => $"api/plans/{_planId}/announcements";

    private Task<HttpResponseMessage> SendAsync(string subject = "Mission update") =>
        _owner.Client.PostAsJsonAsync(P, new { subject, body = "Report to the briefing tent." });

    private static async Task<string?> Reason(HttpResponseMessage res) =>
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString();

    [Fact]
    public async Task A_plan_cannot_send_more_announcements_than_its_daily_count()
    {
        await _f.NewPlayerAsync(_planId, "Dana Ruiz");

        for (int i = 1; i <= 3; i++)
            (await SendAsync($"Update {i}")).StatusCode.Should().Be(HttpStatusCode.Accepted, $"number {i} is within the day");

        HttpResponseMessage fourth = await SendAsync("Update 4");

        fourth.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await Reason(fourth)).Should().Be("tooManyAnnouncements");
    }

    [Fact]
    public async Task A_day_later_the_plan_can_send_again()
    {
        // The counter-check. A limit that never lifts would silence a real game's second day.
        await _f.NewPlayerAsync(_planId, "Dana Ruiz");
        for (int i = 0; i < 3; i++) (await SendAsync($"U{i}")).StatusCode.Should().Be(HttpStatusCode.Accepted);

        _f.Clock.Advance(TimeSpan.FromHours(25));

        (await SendAsync("Next day")).StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task The_recipient_count_is_capped_as_well_as_the_announcement_count()
    {
        // Three announcements to a large side is far more email than three to a small one, and the
        // sending domain cares about the number of emails, not the number of announcements.
        for (int i = 0; i < 4; i++) await _f.NewPlayerAsync(_planId, $"Player {i}");

        // 4 recipients, and the cap is 5, so the first send is fine and the second cannot fit.
        (await SendAsync("First")).StatusCode.Should().Be(HttpStatusCode.Accepted);

        HttpResponseMessage second = await SendAsync("Second");

        second.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await Reason(second)).Should().Be("tooManyRecipientsToday");
    }

    [Fact]
    public async Task Another_plan_is_unaffected()
    {
        // The limits are per plan. One plan reaching its count must not silence everybody else's game.
        await _f.NewPlayerAsync(_planId, "Dana Ruiz");
        for (int i = 0; i < 3; i++) (await SendAsync($"U{i}")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await SendAsync("Over")).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

        (Person otherOwner, Guid otherPlan) = await _f.NewPlanAsync();
        await _f.NewPlayerAsync(otherPlan, "Cole Marsh");

        HttpResponseMessage theirs = await otherOwner.Client.PostAsJsonAsync(
            $"api/plans/{otherPlan}/announcements", new { subject = "Theirs", body = "Our own briefing." });

        theirs.StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task The_recipient_count_is_reserved_before_sending_not_after()
    {
        // It counted NotificationBlast.RecipientCount, which was stored as 0 and filled in later by the
        // background worker. Several announcements in quick succession therefore all read "nothing sent
        // yet" and sailed past the cap -- the same mistake as the decision-email counter: measuring a
        // column that had not been written yet.
        for (int i = 0; i < 3; i++) await _f.NewPlayerAsync(_planId, $"Player {i}");

        // 3 recipients against a cap of 5: the first fits, the second cannot, and the worker has had no
        // chance to write anything in between.
        (await SendAsync("First")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        HttpResponseMessage second = await SendAsync("Second");

        second.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await Reason(second)).Should().Be("tooManyRecipientsToday");
    }

    [Fact]
    public async Task A_side_bigger_than_the_daily_cap_is_told_so_plainly()
    {
        // "Try again tomorrow" would be a lie: a side larger than the daily cap could never send
        // anything, on any day.
        await using var f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?>
        {
            ["Announcements:MaxPerPlanPerDay"] = "10",
            ["Announcements:MaxRecipientsPerPlanPerDay"] = "2",
        });
        (Person owner, Guid planId) = await f.NewPlanAsync();
        for (int i = 0; i < 3; i++) await f.NewPlayerAsync(planId, $"Player {i}");

        HttpResponseMessage res = await owner.Client.PostAsJsonAsync(
            $"api/plans/{planId}/announcements", new { subject = "Briefing", body = "Report in." });

        res.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await Reason(res)).Should().Be("sideLargerThanDailyLimit");
        (await res.Content.ReadAsStringAsync()).Should().Contain("waiting will not help");
    }

    [Fact]
    public async Task The_organizer_can_exempt_a_plan_from_the_recipient_cap()
    {
        // Deployment configuration, not something a faction leader can grant themselves.
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        await using var f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?>
        {
            ["Announcements:MaxRecipientsPerPlanPerDay"] = "1",
            ["Announcements:UnlimitedRecipientPlanIds:0"] = planId.ToString(),
        });

        // The plan and its people have to exist in the database this second factory also talks to.
        for (int i = 0; i < 3; i++) await _f.NewPlayerAsync(planId, $"Player {i}");

        HttpResponseMessage res = await owner.Client.PostAsJsonAsync(
            $"api/plans/{planId}/announcements", new { subject = "Briefing", body = "Report in." });

        res.StatusCode.Should().Be(HttpStatusCode.Accepted,
            "three recipients against a cap of one, but this plan is exempt");
    }

    [Fact]
    public async Task An_announcement_refused_by_the_limit_sends_nothing_and_is_not_logged()
    {
        // A limit that recorded the attempt, or half-sent it, would be worse than none.
        (Person viper, _) = await _f.NewPlayerAsync(_planId, "Dana Ruiz");
        for (int i = 0; i < 3; i++) (await SendAsync($"U{i}")).StatusCode.Should().Be(HttpStatusCode.Accepted);

        (await SendAsync("Refused")).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

        HttpResponseMessage log = await _owner.Client.GetAsync(P);
        JsonElement items = await log.JsonAsync();
        items.EnumerateArray().Select(a => a.GetProperty("subject").GetString())
            .Should().NotContain("Refused");

        // By subject, not by a total count: the three accepted announcements are delivered by a
        // background worker, so a count taken here races with it and would be flaky for a reason that
        // has nothing to do with the limit.
        _f.Email.Sent.Should().NotContain(m => m.Subject.Contains("Refused"), $"{viper.Email} must not be mailed");
    }
}
