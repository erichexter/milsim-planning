using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Fields;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Fields;

/// <summary>
/// "Copy last year's event", K01 (#1088): two plans, one sign-up. Sides, the one-page briefing and the
/// questions are copied; players are not; nothing is emailed on create.
/// </summary>
public class FieldEventTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private const string LastYearText =
        "Winter Op 2026 is on Saturday, January 17, 2026. The gate opens Jan 17 at 09:00. Sign-up closes Jan 15. See you 2026-01-17!";

    private async Task<(Person Owner, Guid FieldId)> NewFieldAsync()
    {
        Person owner = await _f.PersonAsync();
        HttpResponseMessage res = await owner.Client.PostAsJsonAsync("api/fields", new { name = "Cedar Hill Airsoft", location = "Bastrop, TX" });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        Guid fieldId = (await res.JsonAsync()).GetProperty("id").GetGuid();
        (await owner.Client.PutAsJsonAsync($"api/fields/{fieldId}",
            new { name = "Cedar Hill Airsoft", location = "Bastrop, TX", fpsLimits = "AEG 400", waiverUrl = "cedarhill.example/waiver" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        return (owner, fieldId);
    }

    /// <summary>
    /// Last year's event, made from the template, then given what a year of use leaves behind: caps,
    /// a briefing with an everyone section and a leaders-only section, and players.
    /// </summary>
    private async Task<(Guid EventId, Guid[] Plans)> LastYearAsync(Person owner, Guid fieldId)
    {
        HttpResponseMessage res = await owner.Client.PostAsJsonAsync($"api/fields/{fieldId}/events",
            new { name = "Winter Op 2026", startsOn = "2026-01-17", startsAtTime = "10:00", endsAtTime = "15:00", timeZone = "America/Chicago" });
        res.StatusCode.Should().Be(HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        JsonElement made = await res.JsonAsync();
        Guid eventId = made.GetProperty("id").GetGuid();
        Guid[] plans = made.GetProperty("planIds").EnumerateArray().Select(x => x.GetGuid()).ToArray();
        plans.Should().HaveCount(2);

        await _f.DbAsync(async db =>
        {
            foreach (FactionPlan p in await db.FactionPlans.Where(p => plans.Contains(p.Id)).ToListAsync()) p.Cap = 60;
            db.InfoSections.RemoveRange(db.InfoSections.Where(s => plans.Contains(s.FactionPlanId)));
            db.InfoSections.Add(new InfoSection { FactionPlanId = plans[0], Title = "Briefing · Winter Op 2026", BodyMarkdown = LastYearText, Order = 1 });
            db.InfoSections.Add(new InfoSection { FactionPlanId = plans[0], Title = "Leaders: ambush plan", BodyMarkdown = "Hold the creek.", Order = 2, Audience = BriefingAudience.Leaders });
            return await db.SaveChangesAsync();
        });
        for (int i = 0; i < 3; i++) await _f.AddRosterRowAsync(plans[i % 2], $"ly{i}-{Guid.NewGuid():N}@example.com", $"Player {i}");
        return (eventId, plans);
    }

    private static Task<HttpResponseMessage> CopyAsync(Person who, Guid fieldId, Guid from, bool email = true) =>
        who.Client.PostAsJsonAsync($"api/fields/{fieldId}/events",
            new { copyFrom = from, startsOn = "2027-01-16", emailPastPlayers = email });

    [Fact]
    public async Task Year_two_copies_the_sides_briefing_and_questions_but_no_players()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        (Guid lastYear, _) = await LastYearAsync(owner, fieldId);

        JsonElement sources = await owner.Client.GetFromJsonAsync<JsonElement>($"api/fields/{fieldId}/events/sources");
        sources.GetArrayLength().Should().Be(1);
        sources[0].GetProperty("players").GetInt32().Should().Be(3, "K01 shows last year's player count");
        sources[0].GetProperty("suggestedName").GetString().Should().Be("Winter Op 2027");

        HttpResponseMessage res = await CopyAsync(owner, fieldId, lastYear);
        res.StatusCode.Should().Be(HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        JsonElement made = await res.JsonAsync();
        made.GetProperty("name").GetString().Should().Be("Winter Op 2027");
        made.GetProperty("emailPastPlayersOnPublish").GetBoolean().Should().BeTrue();
        Guid[] plans = made.GetProperty("planIds").EnumerateArray().Select(x => x.GetGuid()).ToArray();

        var sides = await _f.DbAsync(db => db.FactionPlans.AsNoTracking().Include(p => p.InfoSections).Include(p => p.Players)
            .Where(p => plans.Contains(p.Id)).OrderBy(p => p.CreatedAt).ToListAsync());
        sides.Select(p => p.SideName).Should().Equal("BLUFOR", "OPFOR");
        sides.Select(p => p.OpforName).Should().Equal("OPFOR", "BLUFOR");
        sides.Should().AllSatisfy(p =>
        {
            p.Cap.Should().Be(60);
            p.StartsOn.Should().Be(new DateOnly(2027, 1, 16));
            p.StartsAtTime.Should().Be(new TimeOnly(10, 0), "the hours come from last year");
            p.TimeZone.Should().Be("America/Chicago");
            p.FieldId.Should().Be(fieldId);
            p.Players.Should().BeEmpty("players are never copied");
            p.InfoSections.Where(s => s.PublishedAt is not null).Should().BeEmpty("a copied section is a draft");
        });

        InfoSection briefing = sides[0].InfoSections.Single(s => s.Order == 1);
        briefing.Title.Should().Be("Briefing · Winter Op 2027");
        briefing.BodyMarkdown.Should().Be(
            "Winter Op 2027 is on Saturday, January 16, 2027. The gate opens Jan 16 at 09:00. Sign-up closes Jan 15. See you 2027-01-16!",
            "the event's own dates move; any other date stays");
        sides[0].InfoSections.Single(s => s.Order == 2).Audience.Should().Be(BriefingAudience.Leaders);

        FieldEvent ev = await _f.DbAsync(db => db.FieldEvents.AsNoTracking().FirstAsync(e => e.Id == made.GetProperty("id").GetGuid()));
        ev.SignUpQuestions.Should().Equal(FieldEventService.QuestionKeys);
        ev.CopiedFromId.Should().Be(lastYear);
        ev.SignUpPublishedAt.Should().BeNull();
    }

    [Fact]
    public async Task No_email_on_create()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        (Guid lastYear, Guid[] oldPlans) = await LastYearAsync(owner, fieldId);
        int deliveries = await _f.DbAsync(db => db.EmailDeliveries.CountAsync());
        int blasts = await _f.DbAsync(db => db.NotificationBlasts.CountAsync());
        _f.Email.Sent.Clear();

        /* "Email last year's players" is ticked: the strongest case. It is a choice for publish. */
        (await CopyAsync(owner, fieldId, lastYear, email: true)).StatusCode.Should().Be(HttpStatusCode.Created);

        /* Give the background sender time to pick up anything that was queued. */
        await Task.Delay(1500);
        _f.Email.Sent.Should().BeEmpty("K01: nothing is emailed until you publish");
        (await _f.DbAsync(db => db.EmailDeliveries.CountAsync())).Should().Be(deliveries);
        (await _f.DbAsync(db => db.NotificationBlasts.CountAsync())).Should().Be(blasts);
        // CONTROL: last year's players are there to be emailed; the test would see a send to them.
        (await _f.DbAsync(db => db.EventPlayers.CountAsync(p => oldPlans.Contains(p.FactionPlanId)))).Should().Be(3);
    }

    [Fact]
    public async Task A_plain_player_never_reads_the_copied_leaders_only_section()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        (Guid lastYear, _) = await LastYearAsync(owner, fieldId);
        JsonElement made = await (await CopyAsync(owner, fieldId, lastYear)).JsonAsync();
        Guid blufor = made.GetProperty("planIds")[0].GetGuid();

        /* Publish everything the copy brought, so the audience is the only thing that hides a section. */
        JsonElement drafts = await owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{blufor}/info-sections");
        foreach (JsonElement s in drafts.EnumerateArray())
            (await owner.Client.PostAsync($"api/plans/{blufor}/info-sections/{s.GetProperty("id").GetGuid()}/publish", null))
                .StatusCode.Should().Be(HttpStatusCode.OK);

        (Person player, _) = await _f.NewPlayerAsync(blufor);
        JsonElement seen = await player.Client.GetFromJsonAsync<JsonElement>($"api/plans/{blufor}/info-sections");
        string[] titles = seen.EnumerateArray().Select(s => s.GetProperty("title").GetString()!).ToArray();
        titles.Should().NotContain("Leaders: ambush plan");
        // CONTROL: the player reads the everyone section, and the owner reads both.
        titles.Should().Contain("Briefing · Winter Op 2027");
        JsonElement all = await owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{blufor}/info-sections");
        all.EnumerateArray().Select(s => s.GetProperty("title").GetString()).Should().Contain("Leaders: ambush plan");
    }

    [Fact]
    public async Task Only_staff_who_lead_last_years_sides_can_copy_them()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        (Guid lastYear, Guid[] oldPlans) = await LastYearAsync(owner, fieldId);
        Person sam = await _f.PersonAsync();
        (await owner.Client.PostAsJsonAsync($"api/fields/{fieldId}/staff", new { email = sam.Email })).StatusCode.Should().Be(HttpStatusCode.OK);

        /* Sam is field staff but leads neither side: no offer, and a direct copy is refused. */
        (await sam.Client.GetFromJsonAsync<JsonElement>($"api/fields/{fieldId}/events/sources")).GetArrayLength().Should().Be(0);
        (await CopyAsync(sam, fieldId, lastYear)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        // Sam can still start from the template: running events is what field staff do.
        (await sam.Client.PostAsJsonAsync($"api/fields/{fieldId}/events", new { startsOn = "2027-03-06" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // CONTROL: once Sam co-leads both sides, the copy works.
        foreach (Guid p in oldPlans)
            await _f.DbAsync(async db =>
            {
                db.FactionStaff.Add(new FactionStaff { FactionPlanId = p, AccountId = sam.Id, Role = StaffRole.CoLeader, AddedAt = DateTimeOffset.UtcNow });
                return await db.SaveChangesAsync();
            });
        (await CopyAsync(sam, fieldId, lastYear)).StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task An_event_from_another_field_cannot_be_copied()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        (Guid lastYear, _) = await LastYearAsync(owner, fieldId);
        HttpResponseMessage other = await owner.Client.PostAsJsonAsync("api/fields", new { name = "Other Field" });
        Guid otherField = (await other.JsonAsync()).GetProperty("id").GetGuid();

        (await CopyAsync(owner, otherField, lastYear)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        // CONTROL: the same person copies it at its own field.
        (await CopyAsync(owner, fieldId, lastYear)).StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task The_template_gives_two_sides_five_hours_and_the_field_rules()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        JsonElement made = await (await owner.Client.PostAsJsonAsync($"api/fields/{fieldId}/events",
            new { startsOn = "2027-01-16", emailPastPlayers = true })).JsonAsync();
        made.GetProperty("name").GetString().Should().Be("Cedar Hill Airsoft 2027");
        made.GetProperty("emailPastPlayersOnPublish").GetBoolean().Should().BeFalse("there is no last year to email");
        Guid[] plans = made.GetProperty("planIds").EnumerateArray().Select(x => x.GetGuid()).ToArray();

        var sides = await _f.DbAsync(db => db.FactionPlans.AsNoTracking().Include(p => p.InfoSections).Include(p => p.Staff)
            .Where(p => plans.Contains(p.Id)).OrderBy(p => p.CreatedAt).ToListAsync());
        sides.Select(p => p.SideName).Should().Equal("BLUFOR", "OPFOR");
        sides.Should().AllSatisfy(p =>
        {
            p.StartsAtTime.Should().Be(new TimeOnly(10, 0));
            p.EndsAtTime.Should().Be(new TimeOnly(15, 0));
            p.Staff.Should().ContainSingle(s => s.AccountId == owner.Id && s.Role == StaffRole.Owner, "the organizer owns both sides");
            p.InfoSections.Single().BodyMarkdown.Should().Contain("AEG 400").And.Contain("https://cedarhill.example/waiver");
        });
    }

    [Fact]
    public async Task The_field_page_lists_the_two_sides_as_one_event()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        (Guid lastYear, Guid[] oldPlans) = await LastYearAsync(owner, fieldId);
        (await CopyAsync(owner, fieldId, lastYear)).StatusCode.Should().Be(HttpStatusCode.Created);

        JsonElement field = await owner.Client.GetFromJsonAsync<JsonElement>($"api/fields/{fieldId}");
        JsonElement events = field.GetProperty("events");
        events.EnumerateArray().Select(e => e.GetProperty("eventName").GetString()).Should().Equal("Winter Op 2027", "Winter Op 2026");
        JsonElement old = events[1];
        old.GetProperty("players").GetInt32().Should().Be(3, "both sides' players are counted");
        old.GetProperty("cap").GetInt32().Should().Be(120);
        old.GetProperty("planId").GetGuid().Should().Be(oldPlans[0], "the line opens the first side");
    }

    [Theory]
    [InlineData("Jan 17 and Jan 1", "Jan 16 and Jan 1")]
    [InlineData("1/17/2026 or 11/17/2026", "1/16/2027 or 11/17/2026")]
    [InlineData("Sat, Jan 17, 2026", "Sat, Jan 16, 2027")]
    [InlineData("Saturday, January 17, 2026", "Saturday, January 16, 2027")]
    [InlineData("17 January 2026", "16 January 2027")]
    public void Only_the_events_own_date_moves(string before, string after)
    {
        var from = new FieldEvent { Name = "Winter Op 2026", StartsOn = new DateOnly(2026, 1, 17) };
        var to = new FieldEvent { Name = "Winter Op 2027", StartsOn = new DateOnly(2027, 1, 16) };
        FieldEventService.UpdateDates(before, from, to).Should().Be(after);
    }

    [Theory]
    [InlineData("Winter Op 2026", "Winter Op 2027")]
    [InlineData("Cedar Hill Winter Op", "Cedar Hill Winter Op 2027")]
    public void This_years_name_moves_the_year_or_adds_one(string last, string next) =>
        FieldEventService.NextName(last, 2026, 2027).Should().Be(next);
}
