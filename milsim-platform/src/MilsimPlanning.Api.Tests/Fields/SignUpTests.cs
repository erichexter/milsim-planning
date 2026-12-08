using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Fields;

/// <summary>
/// The sign-up page, K03 (#1090): one public page per field event, a confirmed email to sign up, the field
/// picks the side, "Play with" puts friends together, and the waiver is a link only.
/// </summary>
public class SignUpTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private sealed record Ev(Person Organizer, Guid FieldId, Guid EventId, Guid Blufor, Guid Opfor);

    /// <summary>A field with a waiver link, and an event from the template. Not published unless asked.</summary>
    private async Task<Ev> EventAsync(bool publish = true, string startsOn = "2027-01-16", Person? organizer = null, Guid? fieldId = null, Guid? copyFrom = null)
    {
        organizer ??= await _f.PersonAsync();
        if (fieldId is null)
        {
            HttpResponseMessage f = await organizer.Client.PostAsJsonAsync("api/fields", new { name = "Cedar Hill Airsoft", location = "Bastrop, TX" });
            f.StatusCode.Should().Be(HttpStatusCode.Created);
            fieldId = (await f.JsonAsync()).GetProperty("id").GetGuid();
            await _f.DbAsync(async db =>
            {
                Field field = await db.Fields.SingleAsync(x => x.Id == fieldId);
                field.WaiverUrl = "https://cedarhill.example/waiver";
                field.EyeProtection = "Full-seal eye protection (ANSI Z87.1+)";
                (await db.Accounts.SingleAsync(a => a.Id == organizer.Id)).DisplayName = "Dee Marsh";
                return await db.SaveChangesAsync();
            });
        }
        object body = copyFrom is { } from
            ? new { copyFrom = from, startsOn, emailPastPlayers = true }
            : new { name = "Winter Op 2027", startsOn, startsAtTime = "10:00", endsAtTime = "15:00", timeZone = "America/Chicago" };
        HttpResponseMessage res = await organizer.Client.PostAsJsonAsync($"api/fields/{fieldId}/events", body);
        res.StatusCode.Should().Be(HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        JsonElement made = await res.JsonAsync();
        Guid[] plans = made.GetProperty("planIds").EnumerateArray().Select(x => x.GetGuid()).ToArray();
        Guid eventId = made.GetProperty("id").GetGuid();
        if (publish) (await organizer.Client.PostAsync($"api/field-events/{eventId}/publish-sign-up", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        return new Ev(organizer, fieldId.Value, eventId, plans[0], plans[1]);
    }

    private async Task<Person> ConfirmedAsync()
    {
        Person p = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(p.Client, p.Email);
        return p;
    }

    private static object Form(string name, string callsign, string? playWith = null) =>
        new { name, callsign, team = "", playWith, emergencyContact = "Pat Ruiz 512-555-0100" };

    private static string Page(Guid eventId) => $"api/sign-up/{eventId}";

    private Task<int> CountAsync(Guid planId) => _f.DbAsync(db => db.EventPlayers.CountAsync(p => p.FactionPlanId == planId));

    // ── The public page ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_page_opens_only_when_the_owner_of_both_sides_publishes_and_it_shows_no_leaders_only_text_or_names()
    {
        Ev ev = await EventAsync(publish: false);
        HttpClient anyone = _f.ClientWith(null);
        (await anyone.GetAsync(Page(ev.EventId))).StatusCode.Should().Be(HttpStatusCode.NotFound, "a copy is not an invitation yet");

        // Nobody but the owner of every side publishes: a plain player, a stranger and a co-leader of one side get 404.
        (Person player, _) = await _f.NewPlayerAsync(ev.Blufor, "Plain Player", "PLAIN");
        foreach (Person who in new[] { player, await _f.PersonAsync(), await _f.NewCoLeaderAsync(ev.Blufor) })
            (await who.Client.PostAsync($"api/field-events/{ev.EventId}/publish-sign-up", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await anyone.GetAsync(Page(ev.EventId))).StatusCode.Should().Be(HttpStatusCode.NotFound);

        await _f.DbAsync(async db =>
        {
            db.InfoSections.Add(new InfoSection { FactionPlanId = ev.Blufor, Title = "Leaders: ambush plan", BodyMarkdown = "Hold the creek.", Order = 9, Audience = BriefingAudience.Leaders, PublishedAt = DateTimeOffset.UtcNow, PublishedTitle = "Leaders: ambush plan", PublishedBodyMarkdown = "Hold the creek.", PublishedAudience = BriefingAudience.Leaders });
            return await db.SaveChangesAsync();
        });
        (await ev.Organizer.Client.PostAsync($"api/field-events/{ev.EventId}/publish-sign-up", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Control: now it opens, with no session at all, and it holds the event.
        foreach (HttpClient c in new[] { anyone, player.Client })
        {
            HttpResponseMessage res = await c.GetAsync(Page(ev.EventId));
            res.StatusCode.Should().Be(HttpStatusCode.OK);
            string body = await res.Content.ReadAsStringAsync();
            body.Should().Contain("Winter Op 2027").And.Contain("cedarhill.example/waiver").And.Contain("Dee Marsh");
            body.Should().NotContain("ambush").And.NotContain("creek").And.NotContain("Plain Player").And.NotContain(player.Email)
                .And.NotContain(ev.Organizer.Email, "the page names the organizer, never their address");
            JsonElement page = await res.JsonAsync();
            page.GetProperty("isOpen").GetBoolean().Should().BeTrue();
            page.GetProperty("closesOn").GetString().Should().Be("2027-01-15");
            page.GetProperty("sides").EnumerateArray().Select(s => s.GetProperty("name").GetString()).Should().Equal("BLUFOR", "OPFOR");
            page.GetProperty("sides")[0].GetProperty("taken").GetInt32().Should().Be(1);
        }
        (await anyone.GetAsync(Page(Guid.NewGuid()))).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ── Signing up ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Signing_up_needs_a_confirmed_email_and_the_field_picks_the_side_with_play_with_linking_friends()
    {
        Ev ev = await EventAsync();
        await _f.AddRosterRowAsync(ev.Blufor, $"b1-{Guid.NewGuid():N}@example.com", "B1", "B1");
        await _f.AddRosterRowAsync(ev.Blufor, $"b2-{Guid.NewGuid():N}@example.com", "B2", "B2");

        Person unconfirmed = await _f.PersonAsync();
        HttpResponseMessage refused = await unconfirmed.Client.PostAsJsonAsync(Page(ev.EventId), Form("Una", "UNA"));
        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await refused.ReasonAsync()).Should().Be("emailNotConfirmed");
        (await _f.ClientWith(null).PostAsJsonAsync(Page(ev.EventId), Form("Anon", "ANON"))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // No side in the form: Ana goes to the smaller side.
        Person ana = await ConfirmedAsync();
        HttpResponseMessage res = await ana.Client.PostAsJsonAsync(Page(ev.EventId), Form("Ana Diaz", "ANA"));
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        (await res.JsonAsync()).GetProperty("planId").GetGuid().Should().Be(ev.Opfor);

        // Make OPFOR the bigger side. Ben names Ana and still goes with her.
        await _f.AddRosterRowAsync(ev.Opfor, $"o1-{Guid.NewGuid():N}@example.com", "O1", "O1");
        await _f.AddRosterRowAsync(ev.Opfor, $"o2-{Guid.NewGuid():N}@example.com", "O2", "O2");
        Person ben = await ConfirmedAsync();
        JsonElement benDone = await (await ben.Client.PostAsJsonAsync(Page(ev.EventId), Form("Ben Cole", "BEN", playWith: "ana"))).JsonAsync();
        benDone.GetProperty("planId").GetGuid().Should().Be(ev.Opfor, "a named friend wins over the smaller side");
        // Control: Cy names nobody and goes to the smaller side.
        Person cy = await ConfirmedAsync();
        (await (await cy.Client.PostAsJsonAsync(Page(ev.EventId), Form("Cy Park", "CY"))).JsonAsync())
            .GetProperty("planId").GetGuid().Should().Be(ev.Blufor);

        EventPlayer benRow = await _f.DbAsync(db => db.EventPlayers.AsNoTracking().SingleAsync(p => p.Email == ben.Email.ToLowerInvariant()));
        benRow.PlayWith.Should().Be("ana");
        benRow.AccountId.Should().Be(ben.Id);
        benRow.EmergencyContact.Should().Be("Pat Ruiz 512-555-0100");
        benRow.ImportSource.Should().Be("Sign-up page");

        // K02's auto-balance keeps the pair together.
        (await ev.Organizer.Client.PostAsync($"api/field-events/{ev.EventId}/balance", null)).EnsureSuccessStatusCode();
        List<EventPlayer> pair = await _f.DbAsync(db => db.EventPlayers.AsNoTracking().Where(p => p.AccountId == ana.Id || p.AccountId == ben.Id).ToListAsync());
        pair.Should().HaveCount(2);
        pair.Select(p => p.SquadId).Distinct().Should().ContainSingle().Which.Should().NotBeNull();

        JsonElement mine = await ben.Client.GetFromJsonAsync<JsonElement>($"{Page(ev.EventId)}/me");
        mine.GetProperty("status").GetString().Should().Be("signedUp");
        (await ConfirmedMineAsync(ev.EventId)).Should().Be("none", "control: somebody else is not signed up");
    }

    private async Task<string> ConfirmedMineAsync(Guid eventId)
    {
        Person p = await ConfirmedAsync();
        return (await p.Client.GetFromJsonAsync<JsonElement>($"{Page(eventId)}/me")).GetProperty("status").GetString()!;
    }

    [Fact]
    public async Task A_player_already_on_the_ticket_export_is_bound_to_their_row_not_added_twice()
    {
        Ev ev = await EventAsync();
        Person dana = await ConfirmedAsync();
        Guid row = await _f.AddRosterRowAsync(ev.Blufor, dana.Email, "Dana Ruiz");
        HttpResponseMessage res = await dana.Client.PostAsJsonAsync(Page(ev.EventId), Form("Dana Ruiz", "VIPER", playWith: "kite"));
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        JsonElement done = await res.JsonAsync();
        done.GetProperty("alreadyOnTheList").GetBoolean().Should().BeTrue();
        done.GetProperty("planId").GetGuid().Should().Be(ev.Blufor);

        EventPlayer bound = await _f.DbAsync(db => db.EventPlayers.AsNoTracking().SingleAsync(p => p.Id == row));
        bound.AccountId.Should().Be(dana.Id);
        bound.Callsign.Should().Be("VIPER");
        bound.PlayWith.Should().Be("kite");
        (await CountAsync(ev.Blufor) + await CountAsync(ev.Opfor)).Should().Be(1);
    }

    [Fact]
    public async Task A_later_sign_up_with_a_callsign_already_at_the_event_is_asked_to_pick_another()
    {
        Ev ev = await EventAsync();
        await _f.AddRosterRowAsync(ev.Blufor, $"h-{Guid.NewGuid():N}@example.com", "First Hawk", "Hawk");
        Person late = await ConfirmedAsync();
        HttpResponseMessage res = await late.Client.PostAsJsonAsync(Page(ev.EventId), Form("Late Hawk", "HAWK"));
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.ReasonAsync()).Should().Be("callsignTaken");
        // Control: another callsign goes through.
        (await late.Client.PostAsJsonAsync(Page(ev.EventId), Form("Late Hawk", "FALCON"))).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Sign_up_closes_the_day_before_and_refuses_when_every_place_is_taken()
    {
        // The test clock is Dec 5, 18:00 UTC: noon in Chicago. An event on Dec 6 closes at the end of Dec 5.
        Ev ev = await EventAsync(startsOn: "2026-12-06");
        await _f.DbAsync(async db =>
        {
            foreach (FactionPlan p in await db.FactionPlans.Where(p => p.FieldEventId == ev.EventId).ToListAsync()) p.Cap = 1;
            return await db.SaveChangesAsync();
        });
        Person a = await ConfirmedAsync(), b = await ConfirmedAsync(), c = await ConfirmedAsync();
        (await a.Client.PostAsJsonAsync(Page(ev.EventId), Form("A", "A1"))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await b.Client.PostAsJsonAsync(Page(ev.EventId), Form("B", "B1"))).StatusCode.Should().Be(HttpStatusCode.OK);
        HttpResponseMessage full = await c.Client.PostAsJsonAsync(Page(ev.EventId), Form("C", "C1"));
        full.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await full.ReasonAsync()).Should().Be("eventFull");

        await _f.DbAsync(async db =>
        {
            foreach (FactionPlan p in await db.FactionPlans.Where(p => p.FieldEventId == ev.EventId).ToListAsync()) p.Cap = 10;
            return await db.SaveChangesAsync();
        });
        _f.Clock.Advance(TimeSpan.FromHours(7));   // 01:00 UTC on Dec 6 is still Dec 5 in Chicago
        (await c.Client.PostAsJsonAsync(Page(ev.EventId), Form("C", "C1"))).StatusCode.Should().Be(HttpStatusCode.OK, "control: still open");
        _f.Clock.Advance(TimeSpan.FromHours(6));   // Dec 6 in Chicago
        Person d = await ConfirmedAsync();
        HttpResponseMessage closed = await d.Client.PostAsJsonAsync(Page(ev.EventId), Form("D", "D1"));
        closed.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await closed.ReasonAsync()).Should().Be("signUpClosed");
        (await (await _f.ClientWith(null).GetAsync(Page(ev.EventId))).JsonAsync()).GetProperty("isOpen").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task No_waiver_acceptance_is_asked_for_or_stored()
    {
        Ev ev = await EventAsync();
        Person p = await ConfirmedAsync();
        // A client that sends a waiver answer anyway: it is not read, and nothing about a waiver lands on the row.
        (await p.Client.PostAsJsonAsync(Page(ev.EventId), new { name = "W", callsign = "W1", emergencyContact = "X 1", waiverAccepted = true }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        typeof(MilsimPlanning.Api.Fields.SignUpRequest).GetProperties().Select(x => x.Name)
            .Should().NotContain(n => n.Contains("Waiver", StringComparison.OrdinalIgnoreCase));
        typeof(EventPlayer).GetProperties().Select(x => x.Name)
            .Should().NotContain(n => n.Contains("Waiver", StringComparison.OrdinalIgnoreCase));
        // Control: the reflection reads real properties.
        typeof(MilsimPlanning.Api.Fields.SignUpRequest).GetProperties().Select(x => x.Name).Should().Contain("PlayWith");
    }

    [Fact]
    public async Task The_emergency_contact_never_reaches_a_player_on_the_side()
    {
        Ev ev = await EventAsync();
        Person ana = await ConfirmedAsync();
        (await ana.Client.PostAsJsonAsync(Page(ev.EventId), Form("Ana Diaz", "ANA"))).EnsureSuccessStatusCode();
        Guid side = (await _f.DbAsync(db => db.EventPlayers.SingleAsync(p => p.AccountId == ana.Id))).FactionPlanId;
        (Person player, _) = await _f.NewPlayerAsync(side, "Plain Player", "PLAIN");

        HttpResponseMessage roster = await player.Client.GetAsync($"api/plans/{side}/roster");
        roster.StatusCode.Should().Be(HttpStatusCode.OK);
        string body = await roster.Content.ReadAsStringAsync();
        body.Should().Contain("ANA", "control: the player reads the roster with Ana on it");
        body.Should().NotContain("555-0100");
        (await (await ana.Client.GetAsync($"{Page(ev.EventId)}/me")).Content.ReadAsStringAsync()).Should().NotContain("555-0100");
        (await (await _f.ClientWith(null).GetAsync(Page(ev.EventId))).Content.ReadAsStringAsync()).Should().NotContain("555-0100");
    }

    // ── Publishing ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Publishing_emails_last_years_players_once_and_never_this_years()
    {
        Ev last = await EventAsync(startsOn: "2026-01-17");
        string returning = $"ret-{Guid.NewGuid():N}@example.com", already = $"tix-{Guid.NewGuid():N}@example.com";
        await _f.AddRosterRowAsync(last.Blufor, returning, "Returning");
        await _f.AddRosterRowAsync(last.Opfor, already, "Bought A Ticket");

        Ev year2 = await EventAsync(publish: false, organizer: last.Organizer, fieldId: last.FieldId, copyFrom: last.EventId);
        await _f.AddRosterRowAsync(year2.Blufor, already, "Bought A Ticket");   // the field's ticket export
        _f.Email.Sent.Should().NotContain(m => m.To == returning, "nothing is emailed before publish");

        JsonElement done = await (await last.Organizer.Client.PostAsync($"api/field-events/{year2.EventId}/publish-sign-up", null)).JsonAsync();
        done.GetProperty("emailed").GetInt32().Should().Be(1);
        OutgoingMatch(await _f.Email.WaitForAsync(m => m.To == returning), year2.EventId);
        _f.Email.Sent.Should().NotContain(m => m.To == already);

        // A second publish emails nobody.
        int sent = _f.Email.Sent.Count;
        (await (await last.Organizer.Client.PostAsync($"api/field-events/{year2.EventId}/publish-sign-up", null)).JsonAsync())
            .GetProperty("emailed").GetInt32().Should().Be(0);
        await Task.Delay(300);
        _f.Email.Sent.Count.Should().Be(sent);
        (await last.Organizer.Client.GetFromJsonAsync<JsonElement>($"api/field-events/{year2.EventId}"))
            .GetProperty("signUpPublishedAt").ValueKind.Should().Be(JsonValueKind.String);
    }

    private static void OutgoingMatch(MilsimPlanning.Api.Email.OutgoingEmail mail, Guid eventId)
    {
        mail.Subject.Should().Contain("Sign-up is open");
        mail.Text.Should().Contain($"/events/{eventId:D}/sign-up");
    }
}
