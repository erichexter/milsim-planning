using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Announcements;

/// <summary>Announcements by email (old notification blasts, CM1): staff send, bound players receive, text is encoded.</summary>
public class AnnouncementTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    private string P => $"api/plans/{_planId}/announcements";

    [Fact]
    public async Task An_announcement_goes_to_bound_players_only_and_is_logged()
    {
        (Person viper, _) = await _f.NewPlayerAsync(_planId, "Dana Ruiz");
        await _f.AddRosterRowAsync(_planId, "pasted@test.com", "Never confirmed");

        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(P, new { subject = "Mission update", body = "Report to the briefing tent." });
        res.StatusCode.Should().Be(HttpStatusCode.Accepted);
        JsonElement r = await res.JsonAsync();
        r.GetProperty("recipientCount").GetInt32().Should().Be(1);
        Guid blastId = r.GetProperty("blastId").GetGuid();

        var mail = await _f.Email.WaitForAsync(m => m.To == viper.Email && m.Subject.Contains("Mission update"));
        mail.Text.Should().Contain("Report to the briefing tent.");
        _f.Email.Sent.Should().NotContain(m => m.To == "pasted@test.com");

        NotificationBlast blast = await _f.DbAsync(db => db.NotificationBlasts.SingleAsync(b => b.Id == blastId));
        blast.FactionPlanId.Should().Be(_planId);
        blast.Subject.Should().Be("Mission update");
        blast.Body.Should().Be("Report to the briefing tent.");
        (await _f.DbAsync(db => db.PlanActivities.AnyAsync(a => a.FactionPlanId == _planId && a.Action == "announcement.sent"))).Should().BeTrue();
    }

    [Fact]
    public async Task Leader_text_reaches_the_inbox_encoded_not_as_live_HTML()
    {
        (Person viper, _) = await _f.NewPlayerAsync(_planId, "Dana Ruiz");
        string evil = "<a href=\"https://evil.test/login\">Re-confirm your account</a><script>steal()</script>";

        await _owner.Client.PostAsJsonAsync(P, new { subject = "<img src=x onerror=alert(1)>", body = evil + "\nLine two" });

        var mail = await _f.Email.WaitForAsync(m => m.To == viper.Email && m.Subject.Contains("onerror"));
        mail.Html.Should().NotContain("<script>").And.NotContain("<a href").And.NotContain("<img");
        mail.Html.Should().Contain("&lt;script&gt;steal()&lt;/script&gt;").And.Contain("&lt;img src=x onerror=alert(1)&gt;");
        mail.Html.Should().Contain("<br>Line two", "line breaks are kept");
    }

    [Fact]
    public async Task The_log_is_newest_first_and_readable_by_players()
    {
        (Person player, _) = await _f.NewPlayerAsync(_planId);
        await _owner.Client.PostAsJsonAsync(P, new { subject = "Older", body = "a" });
        _f.Clock.Advance(TimeSpan.FromMinutes(5));
        await _owner.Client.PostAsJsonAsync(P, new { subject = "Newer", body = "b" });

        JsonElement list = await player.Client.GetFromJsonAsync<JsonElement>(P);
        list.EnumerateArray().Select(b => b.GetProperty("subject").GetString()).Should().Equal("Newer", "Older");
    }

    [Fact]
    public async Task Players_cannot_send_strangers_get_404_and_blanks_are_refused()
    {
        (Person player, _) = await _f.NewPlayerAsync(_planId);
        (await player.Client.PostAsJsonAsync(P, new { subject = "x", body = "y" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        Person stranger = await _f.PersonAsync();
        (await stranger.Client.PostAsJsonAsync(P, new { subject = "x", body = "y" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.Client.GetAsync(P)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(P, new { subject = " ", body = "y" });
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await _f.DbAsync(db => db.NotificationBlasts.CountAsync(b => b.FactionPlanId == _planId))).Should().Be(0);
    }
}
