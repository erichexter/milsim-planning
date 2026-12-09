using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Email;
using MilsimPlanning.Api.Plans;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Plans;

/// <summary>
/// #1128: Planning deletes an ended plan 12 months after its end date. The owner is warned first and can choose Keep.
///
/// <para>THE QUESTIONS. Does an old plan get exactly one warning, to its owner, and then go no sooner than 30 days
/// later? Does a plan that is not old yet stay untouched (the control)? Does Keep stop the delete, and may only the
/// owner choose it? Does a plan the owner's Delete would refuse (a side in Tracking) stay, warning and all? Does a
/// warning that could not be sent hold the delete back?</para>
///
/// <para>The test clock starts at 2026-12-05 18:00Z. An end date of 2025-11-20 is due on 2026-11-21: past.</para>
/// </summary>
public class PlanRetentionTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private static readonly DateOnly Old = new(2025, 11, 20);
    private static readonly DateOnly Recent = new(2026, 6, 1);

    public Task InitializeAsync() { _f = new PlanningApiFactory(pg.ConnectionString); return Task.CompletedTask; }
    public async Task DisposeAsync() => await _f.DisposeAsync();

    private Task SweepAsync() => _f.Services.GetRequiredService<IEnumerable<IHostedService>>()
        .OfType<PlanRetentionSweeper>().Single().SweepOnceAsync(CancellationToken.None);

    private Task SetAsync(Guid planId, Action<FactionPlan> change) => _f.DbAsync(async db =>
    {
        change(await db.FactionPlans.SingleAsync(p => p.Id == planId));
        return await db.SaveChangesAsync();
    });

    private Task<FactionPlan?> PlanAsync(Guid planId) => _f.DbAsync(db => db.FactionPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planId));

    private List<OutgoingEmail> Warnings(string to) =>
        _f.Email.Sent.Where(m => m.To == to && m.Subject.Contains("will be deleted")).ToList();

    private async Task<(Person Owner, Guid PlanId)> PlanEndedAsync(DateOnly? endsOn, string side = "Task Force Raven")
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync(side, confirmOwner: true);
        await SetAsync(planId, p => p.EndsOn = endsOn);
        await _f.NewPlayerAsync(planId, "On The Roster");
        return (owner, planId);
    }

    [Fact]
    public async Task An_old_plan_gets_one_warning_and_goes_30_days_later_while_a_recent_plan_is_untouched()
    {
        (Person owner, Guid doomed) = await PlanEndedAsync(Old);
        (Person other, Guid recent) = await PlanEndedAsync(Recent, "Task Force Kestrel");

        await SweepAsync();

        List<OutgoingEmail> sent = Warnings(owner.Email);
        sent.Should().ContainSingle("the owner is warned once");
        sent[0].Subject.Should().Contain("January 4, 2027", "the date is 30 days after the warning, because the due date has passed");
        sent[0].Text.Should().Contain($"/plan/plans/{doomed:D}/settings/danger", "the email links to the Keep button");
        Warnings(other.Email).Should().BeEmpty("a plan that ended in June 2026 is not due");
        (await PlanAsync(doomed))!.RetentionWarnedAt.Should().Be(_f.Clock.GetUtcNow());

        // A second pass does not warn again, and a warning is not a delete.
        await SweepAsync();
        Warnings(owner.Email).Should().ContainSingle();
        (await PlanAsync(doomed)).Should().NotBeNull();

        _f.Clock.Advance(TimeSpan.FromDays(29));
        await SweepAsync();
        (await PlanAsync(doomed)).Should().NotBeNull("the owner has 30 days from the warning");

        _f.Clock.Advance(TimeSpan.FromDays(1));
        await SweepAsync();
        (await PlanAsync(doomed)).Should().BeNull("30 days after the warning, the plan goes");
        (await _f.DbAsync(db => db.EventPlayers.CountAsync(p => p.FactionPlanId == doomed))).Should().Be(0, "its roster goes with it");

        // Control: the recent plan and its roster are untouched.
        (await PlanAsync(recent)).Should().NotBeNull();
        (await _f.DbAsync(db => db.EventPlayers.CountAsync(p => p.FactionPlanId == recent))).Should().BeGreaterThan(0);
        Warnings(other.Email).Should().BeEmpty();
    }

    [Fact]
    public async Task Keep_stops_the_delete_and_only_the_owner_may_choose_it()
    {
        (Person owner, Guid planId) = await PlanEndedAsync(Old);
        await SweepAsync();
        Warnings(owner.Email).Should().ContainSingle();
        (await owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{planId}/withdraw")).GetProperty("keepOffered").GetBoolean()
            .Should().BeTrue("the warning links to this page, so Keep must be there");

        Person coLeader = await _f.NewCoLeaderAsync(planId);
        (Person player, _) = await _f.NewPlayerAsync(planId, "Bystander");
        Person stranger = await _f.PersonAsync();
        foreach (Person who in new[] { coLeader, player, stranger })
            (await who.Client.PostAsync($"api/plans/{planId}/keep", null)).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        (await PlanAsync(planId))!.RetentionKeptAt.Should().BeNull("a refused Keep changes nothing");

        HttpResponseMessage res = await owner.Client.PostAsync($"api/plans/{planId}/keep", null);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        DateTimeOffset at = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deletesAt").GetDateTimeOffset();
        at.Should().Be(_f.Clock.GetUtcNow().AddMonths(12), "Keep counts the 12 months again from now");
        (await PlanAsync(planId))!.RetentionWarnedAt.Should().BeNull("Keep clears the warning");

        // The Danger zone shows the same date.
        JsonElement view = await owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{planId}/withdraw");
        view.GetProperty("deletesAt").GetDateTimeOffset().Should().Be(at);
        view.GetProperty("keepOffered").GetBoolean().Should().BeFalse("a year away, Keep changes nothing the owner can see");

        _f.Clock.Advance(TimeSpan.FromDays(40));
        await SweepAsync();
        (await PlanAsync(planId)).Should().NotBeNull("a kept plan stays");
        Warnings(owner.Email).Should().ContainSingle("no new warning until 30 days before the new date");
    }

    [Fact]
    public async Task A_side_in_Tracking_and_a_plan_with_no_dates_are_neither_warned_nor_deleted()
    {
        (Person inTracking, Guid trackingPlan) = await PlanEndedAsync(Old);
        await SetAsync(trackingPlan, p => p.Status = PlanStatus.InTracking);
        (Person undated, Guid undatedPlan) = await PlanEndedAsync(null, "Task Force Kestrel");
        await SetAsync(undatedPlan, p => p.CreatedAt = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero));

        await SweepAsync();
        _f.Clock.Advance(TimeSpan.FromDays(31));
        await SweepAsync();

        Warnings(inTracking.Email).Should().BeEmpty("the owner's Delete refuses a side in Tracking, so a warning would name a false date");
        Warnings(undated.Email).Should().BeEmpty("a plan with no dates has not ended");
        (await PlanAsync(trackingPlan)).Should().NotBeNull();
        (await PlanAsync(undatedPlan)).Should().NotBeNull();

        // Control: withdrawn (ended), the same plan is warned.
        await SetAsync(trackingPlan, p => p.Status = PlanStatus.Ended);
        await SweepAsync();
        Warnings(inTracking.Email).Should().ContainSingle();
    }

    [Fact]
    public async Task A_warning_that_could_not_be_sent_is_not_recorded_so_no_delete_follows()
    {
        (Person owner, Guid planId) = await PlanEndedAsync(Old);
        _f.Email.Fail = true;
        await SweepAsync();
        (await PlanAsync(planId))!.RetentionWarnedAt.Should().BeNull();

        _f.Clock.Advance(TimeSpan.FromDays(31));
        await SweepAsync();
        (await PlanAsync(planId)).Should().NotBeNull("no plan goes without a warning that reached the mail service");

        // Control: once mail works, the warning goes and is recorded.
        _f.Email.Fail = false;
        await SweepAsync();
        Warnings(owner.Email).Should().ContainSingle();
        (await PlanAsync(planId))!.RetentionWarnedAt.Should().NotBeNull();
    }

    [Fact]
    public void The_rule_counts_from_the_day_after_the_end_or_the_start_and_from_Keep_when_that_is_later()
    {
        var p = new FactionPlan { EndsOn = new DateOnly(2026, 3, 14) };
        PlanRetention.DueAt(p).Should().Be(new DateTimeOffset(2027, 3, 15, 0, 0, 0, TimeSpan.Zero));
        PlanRetention.DueAt(new FactionPlan { StartsOn = new DateOnly(2026, 3, 14) }).Should().Be(PlanRetention.DueAt(p), "a one-day event ends on its start");
        PlanRetention.DueAt(new FactionPlan()).Should().BeNull();

        p.RetentionKeptAt = new DateTimeOffset(2027, 2, 1, 12, 0, 0, TimeSpan.Zero);
        PlanRetention.DueAt(p).Should().Be(new DateTimeOffset(2028, 2, 1, 12, 0, 0, TimeSpan.Zero));
        p.RetentionKeptAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        PlanRetention.DueAt(p).Should().Be(new DateTimeOffset(2027, 3, 15, 0, 0, 0, TimeSpan.Zero), "a Keep before the end changes nothing");
    }
}
