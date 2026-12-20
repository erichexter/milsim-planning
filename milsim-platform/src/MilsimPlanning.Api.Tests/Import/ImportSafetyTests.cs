using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Import;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Import;

/// <summary>
/// The two findings of the M1a review that touch import safety (#1227, M1 and M11).
///
/// <para>M1: a plan with no short name used to import BOTH sides of a ticket export. M11: an
/// account that never confirmed its email could mail 500 strangers from our domain, as often as it
/// liked. Each test has a control, so "refuse everything" cannot pass.</para>
/// </summary>
public class ImportSafetyTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private static async Task<JsonElement> PreviewAsync(Person owner, Guid planId, string text, bool allSides = false)
    {
        // A FILE, as the ticket export is: a paste has no side column of its own.
        using var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(text));
        part.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/csv");
        form.Add(part, "file", "tickets.csv");
        HttpResponseMessage res = await owner.Client.PostAsync(
            $"api/plans/{planId}/import/preview{(allSides ? "?allSides=true" : string.Empty)}", form);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Task<HttpResponseMessage> CommitAsync(Person owner, Guid planId, JsonElement preview, bool email) =>
        owner.Client.PostAsJsonAsync($"api/plans/{planId}/import/commit{(email ? "?email=true" : string.Empty)}", preview);

    private const string TwoSides =
        "Name,Email,Team\n"
        + "Dana Ruiz,dana.ruiz@example.com,Task Force Raven\n"
        + "Sam Patel,sam.patel@example.com,Task Force Viper\n"
        + "Rae Lin,rae.lin@example.com,Task Force Viper\n";

    [Fact]
    public async Task A_plan_with_no_short_name_filters_the_export_by_its_side_name()
    {
        // NewPlanAsync makes a plan with NO short name, which is the case the review found.
        (Person owner, Guid planId) = await _f.NewPlanAsync(sideName: "Task Force Raven");

        JsonElement preview = await PreviewAsync(owner, planId, TwoSides);

        preview.GetProperty("players").GetArrayLength().Should().Be(1, "only Raven's row belongs to this side");
        preview.GetProperty("players")[0].GetProperty("name").GetString().Should().Be("Dana Ruiz");
    }

    [Fact]
    public async Task Ticking_all_sides_still_brings_every_row()
    {
        // The control: the fix must not turn the filter on for a leader who asked for every side.
        (Person owner, Guid planId) = await _f.NewPlanAsync(sideName: "Task Force Raven");

        JsonElement preview = await PreviewAsync(owner, planId, TwoSides, allSides: true);

        preview.GetProperty("players").GetArrayLength().Should().Be(3);
    }

    private static string Paste(int rows, string prefix = "p")
    {
        var sb = new System.Text.StringBuilder("Name,Email\n");
        for (int i = 0; i < rows; i++) sb.Append($"Player {i},{prefix}{i}@example.com\n");
        return sb.ToString();
    }

    [Fact]
    public async Task An_unconfirmed_account_cannot_send_a_mail_out_and_nothing_is_stored()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync(confirmOwner: false);
        JsonElement preview = await PreviewAsync(owner, planId, Paste(3, "unc"));

        HttpResponseMessage res = await CommitAsync(owner, planId, preview, email: true);

        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await res.Content.ReadAsStringAsync()).Should().Contain("emailNotConfirmed");
        int stored = await _f.DbAsync(async db => await db.EventPlayers
            .CountAsync(x => x.FactionPlanId == planId && x.Email!.StartsWith("unc")));
        stored.Should().Be(0, "a refused import stores nothing");
        await Task.Delay(500);
        _f.Email.Sent.Should().NotContain(m => m.To.StartsWith("unc"));
    }

    [Fact]
    public async Task An_unconfirmed_account_can_still_import_without_mail()
    {
        // Control: the gate guards the mail-out, not the import.
        (Person owner, Guid planId) = await _f.NewPlanAsync(confirmOwner: false);
        JsonElement preview = await PreviewAsync(owner, planId, Paste(3, "unc"));

        (await CommitAsync(owner, planId, preview, email: false)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_confirmed_account_over_its_daily_limit_is_refused_and_a_new_plan_does_not_reset_it()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync(confirmOwner: true);
        int already = ImportCommitService.MaxInvitesPerAccountPerDay - 2;

        // The account already mailed most of its day on ANOTHER plan.
        Guid other = (await _f.NewPlanAsync()).PlanId;
        await _f.DbAsync(async db =>
        {
            db.PlanActivities.Add(new PlanActivity
            {
                FactionPlanId = other, AccountId = owner.Id, Action = "roster.invited",
                Detail = already.ToString(), Via = "web", At = _f.Clock.GetUtcNow().AddHours(-1),
            });
            return await db.SaveChangesAsync();
        });

        JsonElement preview = await PreviewAsync(owner, planId, Paste(3, "day"));
        HttpResponseMessage res = await CommitAsync(owner, planId, preview, email: true);

        res.StatusCode.Should().Be((HttpStatusCode)429);
        (await res.Content.ReadAsStringAsync()).Should().Contain("dailyInviteLimit");
        int stored = await _f.DbAsync(async db => await db.EventPlayers
            .CountAsync(x => x.FactionPlanId == planId && x.Email!.StartsWith("day")));
        stored.Should().Be(0);

        // Control: two addresses fit in the two that are left.
        JsonElement small = await PreviewAsync(owner, planId, Paste(2, "ok"));
        (await CommitAsync(owner, planId, small, email: true)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Mail_sent_more_than_a_day_ago_does_not_count()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync(confirmOwner: true);
        await _f.DbAsync(async db =>
        {
            db.PlanActivities.Add(new PlanActivity
            {
                FactionPlanId = planId, AccountId = owner.Id, Action = "roster.invited",
                Detail = ImportCommitService.MaxInvitesPerAccountPerDay.ToString(), Via = "web",
                At = _f.Clock.GetUtcNow().AddHours(-25),
            });
            return await db.SaveChangesAsync();
        });

        JsonElement preview = await PreviewAsync(owner, planId, Paste(3, "old"));
        (await CommitAsync(owner, planId, preview, email: true)).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
