using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;
using MilsimPlanning.Api.Tests.Send;

namespace MilsimPlanning.Api.Tests.Fields;

/// <summary>
/// The event page, K02 (#1089): both sides on one page, the auto-balance, walk-ups and "Send both".
/// Sends run against <see cref="FakeTrackingGame"/>: no test here can reach a real Tracking.
/// </summary>
public class FieldEventPageTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private FakeTrackingGame _game = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?> { ["Send:Enabled"] = "true" });
        _game = new FakeTrackingGame();
        _f.TrackingApi.Game = _game;
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await SendFixture.DisposeSettledAsync(_f);

    /// <summary>A field and this year's event from the template: BLUFOR and OPFOR, owned by the organizer.</summary>
    private async Task<(Person Organizer, Guid EventId, Guid Blufor, Guid Opfor)> EventAsync()
    {
        Person organizer = await _f.PersonAsync();
        HttpResponseMessage res = await organizer.Client.PostAsJsonAsync("api/fields", new { name = "Cedar Hill Airsoft", location = "Bastrop, TX" });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        Guid fieldId = (await res.JsonAsync()).GetProperty("id").GetGuid();
        res = await organizer.Client.PostAsJsonAsync($"api/fields/{fieldId}/events",
            new { name = "Winter Op 2027", startsOn = "2027-01-16", startsAtTime = "10:00", endsAtTime = "15:00", timeZone = "America/Chicago" });
        res.StatusCode.Should().Be(HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        JsonElement made = await res.JsonAsync();
        Guid[] plans = made.GetProperty("planIds").EnumerateArray().Select(x => x.GetGuid()).ToArray();
        return (organizer, made.GetProperty("id").GetGuid(), plans[0], plans[1]);
    }

    private Task<Guid> RowAsync(Guid planId, string name, string callsign, string? playWith = null, string? team = null) =>
        _f.DbAsync(async db =>
        {
            var row = new EventPlayer { FactionPlanId = planId, Email = $"{callsign.ToLowerInvariant()}-{Guid.NewGuid():N}@example.com", Name = name, Callsign = callsign, PlayWith = playWith, TeamAffiliation = team };
            db.EventPlayers.Add(row);
            await db.SaveChangesAsync();
            return row.Id;
        });

    private static string Route(Guid eventId, string path = "") => $"api/field-events/{eventId}{path}";

    // ── Auto-balance ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Auto_balance_evens_the_sides_into_squads_and_keeps_friends_in_one_squad()
    {
        (Person organizer, Guid eventId, Guid blufor, Guid opfor) = await EventAsync();
        // Everyone signed up on BLUFOR: 20 players, 6 friend pairs by "play with", one team of 3.
        var pairs = new List<(Guid, Guid)>();
        for (int i = 0; i < 6; i++)
            pairs.Add((await RowAsync(blufor, $"Asker {i}", $"ASK{i}", playWith: $"Friend {i}"), await RowAsync(blufor, $"Friend {i}", $"FRI{i}")));
        Guid[] team = [await RowAsync(blufor, "H1", "H1", team: "Hornets"), await RowAsync(blufor, "H2", "H2", team: "hornets"), await RowAsync(blufor, "H3", "H3", team: "Hornets")];
        for (int i = 0; i < 5; i++) await RowAsync(blufor, $"Solo {i}", $"SOLO{i}");

        HttpResponseMessage res = await organizer.Client.PostAsync(Route(eventId, "/balance"), null);
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        JsonElement done = await res.JsonAsync();

        JsonElement sides = done.GetProperty("event").GetProperty("sides");
        sides[0].GetProperty("players").GetInt32().Should().Be(10);
        sides[1].GetProperty("players").GetInt32().Should().Be(10);
        sides[0].GetProperty("notInSquad").GetInt32().Should().Be(0);
        sides[0].GetProperty("squads").EnumerateArray().Select(q => q.GetProperty("name").GetString()).Should().Equal("Alpha", "Bravo");
        done.GetProperty("groups").GetInt32().Should().Be(7);
        done.GetProperty("moved").GetInt32().Should().Be(7);

        List<EventPlayer> rows = await _f.DbAsync(db => db.EventPlayers.AsNoTracking().Where(p => p.FactionPlanId == blufor || p.FactionPlanId == opfor).ToListAsync());
        EventPlayer Row(Guid id) => rows.Single(r => r.Id == id);
        foreach ((Guid a, Guid b) in pairs)
        {
            Row(a).FactionPlanId.Should().Be(Row(b).FactionPlanId);
            Row(a).SquadId.Should().NotBeNull().And.Be(Row(b).SquadId);
        }
        team.Select(id => Row(id).SquadId).Distinct().Should().ContainSingle();
        // Control: the friends are not together by luck. The pairs are on BOTH sides, so the rule did the work.
        pairs.Select(p => Row(p.Item1).FactionPlanId).Distinct().Should().HaveCount(2);
    }

    [Fact]
    public async Task Auto_balance_refuses_once_a_side_is_in_Tracking()
    {
        (Person organizer, Guid eventId, Guid blufor, _) = await EventAsync();
        await RowAsync(blufor, "A", "A1");
        (await organizer.Client.PostAsync(Route(eventId, "/balance"), null)).StatusCode.Should().Be(HttpStatusCode.OK, "control");
        await _f.DbAsync(async db => { (await db.FactionPlans.SingleAsync(p => p.Id == blufor)).Status = PlanStatus.InTracking; return await db.SaveChangesAsync(); });
        HttpResponseMessage res = await organizer.Client.PostAsync(Route(eventId, "/balance"), null);
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.ReasonAsync()).Should().Be("alreadySent");
    }

    [Fact]
    public async Task A_signup_file_with_a_play_with_column_keeps_who_each_player_named()
    {
        (Person organizer, _, Guid blufor, _) = await EventAsync();
        string csv = "Name,Email,Callsign,Play With\nAna,ana@example.com,ANA,BEN\nBen,ben@example.com,BEN,\n";
        using var form = new MultipartFormDataContent { { new StringContent(csv), "file", "signups.csv" } };
        (await organizer.Client.PostAsync($"api/plans/{blufor}/roster/commit", form)).StatusCode.Should().Be(HttpStatusCode.OK);
        List<EventPlayer> rows = await _f.DbAsync(db => db.EventPlayers.AsNoTracking().Where(p => p.FactionPlanId == blufor).OrderBy(p => p.Name).ToListAsync());
        rows.Select(r => r.PlayWith).Should().Equal("BEN", null);
    }

    // ── Walk-ups ─────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_walk_up_lands_on_the_smaller_side_and_a_named_friend_wins()
    {
        (Person organizer, Guid eventId, Guid blufor, Guid opfor) = await EventAsync();
        await RowAsync(blufor, "B1", "B1"); await RowAsync(blufor, "B2", "B2"); await RowAsync(opfor, "O1", "O1");
        (await organizer.Client.PostAsync(Route(eventId, "/balance"), null)).EnsureSuccessStatusCode();
        // After the balance: 2 and 1, or 1 and 2. Read which side is smaller.
        JsonElement page = await organizer.Client.GetFromJsonAsync<JsonElement>(Route(eventId));
        JsonElement[] sides = page.GetProperty("sides").EnumerateArray().ToArray();
        Guid smaller = sides.MinBy(s => s.GetProperty("players").GetInt32()).GetProperty("planId").GetGuid();
        Guid bigger = sides.MaxBy(s => s.GetProperty("players").GetInt32()).GetProperty("planId").GetGuid();
        smaller.Should().NotBe(bigger);

        HttpResponseMessage res = await organizer.Client.PostAsJsonAsync(Route(eventId, "/walk-ups"), new { name = "Walk Up", callsign = "WALK" });
        res.StatusCode.Should().Be(HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        JsonElement placed = await res.JsonAsync();
        placed.GetProperty("planId").GetGuid().Should().Be(smaller);
        placed.GetProperty("squad").GetString().Should().Be("Alpha", "the side's smallest squad");

        // Now the sides are even (2 and 2). A walk-up who names a friend goes with the friend.
        string friend = (await _f.DbAsync(db => db.EventPlayers.Where(p => p.FactionPlanId == bigger).Select(p => p.Callsign).FirstAsync()))!;
        Guid friendSquad = (await _f.DbAsync(db => db.EventPlayers.Where(p => p.Callsign == friend && p.FactionPlanId == bigger).Select(p => p.SquadId).FirstAsync()))!.Value;
        await organizer.Client.PostAsJsonAsync(Route(eventId, "/walk-ups"), new { name = "Tie", callsign = "TIE" });   // 3 and 2 or 2 and 3
        JsonElement withFriend = await (await organizer.Client.PostAsJsonAsync(Route(eventId, "/walk-ups"), new { name = "Pal", callsign = "PAL", playWith = friend.ToLowerInvariant() })).JsonAsync();
        withFriend.GetProperty("planId").GetGuid().Should().Be(bigger);
        EventPlayer pal = await _f.DbAsync(db => db.EventPlayers.SingleAsync(p => p.Callsign == "PAL"));
        pal.SquadId.Should().Be(friendSquad);
        pal.ImportSource.Should().Be("Walk-up");
    }

    // ── Who can see the page ─────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Only_a_leader_of_every_side_opens_the_page_and_a_plain_player_never_reads_the_leaders_only_section()
    {
        (Person organizer, Guid eventId, Guid blufor, Guid opfor) = await EventAsync();
        await _f.DbAsync(async db =>
        {
            db.InfoSections.Add(new InfoSection { FactionPlanId = blufor, Title = "Leaders: ambush plan", BodyMarkdown = "Hold the creek.", Order = 9, Audience = BriefingAudience.Leaders, PublishedAt = DateTimeOffset.UtcNow, PublishedTitle = "Leaders: ambush plan", PublishedBodyMarkdown = "Hold the creek.", PublishedAudience = BriefingAudience.Leaders });
            return await db.SaveChangesAsync();
        });
        (Person player, _) = await _f.NewPlayerAsync(blufor, "Plain Player", "PLAIN");
        Person stranger = await _f.PersonAsync();
        Person oneSide = await _f.NewCoLeaderAsync(blufor);

        object walkUp = new { name = "X", callsign = "X" };
        foreach (Person who in new[] { player, stranger, oneSide })
        {
            HttpResponseMessage get = await who.Client.GetAsync(Route(eventId));
            get.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await get.Content.ReadAsStringAsync()).Should().NotContain("ambush").And.NotContain("creek");
            (await who.Client.PostAsync(Route(eventId, "/balance"), null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await who.Client.PostAsJsonAsync(Route(eventId, "/walk-ups"), walkUp)).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await who.Client.PostAsJsonAsync(Route(eventId, "/send"), new { when = "now" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        (await stranger.Client.GetAsync(Route(Guid.NewGuid()))).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Control: the organizer opens it. The section is counted, and its text is still not on the page.
        HttpResponseMessage ok = await organizer.Client.GetAsync(Route(eventId));
        ok.StatusCode.Should().Be(HttpStatusCode.OK);
        string body = await ok.Content.ReadAsStringAsync();
        body.Should().NotContain("ambush").And.NotContain("creek");
        (await ok.JsonAsync()).GetProperty("briefing").GetProperty("published").GetInt32().Should().Be(1);
        // A co-leader of BOTH sides opens it too.
        await _f.DbAsync(async db => { db.FactionStaff.Add(new FactionStaff { FactionPlanId = opfor, AccountId = oneSide.Id, Role = StaffRole.CoLeader, AddedAt = DateTimeOffset.UtcNow }); return await db.SaveChangesAsync(); });
        (await oneSide.Client.GetAsync(Route(eventId))).StatusCode.Should().Be(HttpStatusCode.OK);
        // But only the owner of both sends both.
        (await oneSide.Client.PostAsJsonAsync(Route(eventId, "/send"), new { when = "now" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ── Send both ────────────────────────────────────────────────────────────────────────────────

    private async Task ReadyAsync(Person organizer, Guid planId, string callsign)
    {
        (await organizer.Client.PutAsync($"api/plans/{planId}/map/boundary", JsonContent.Create(JsonDocument.Parse(SendFixture.Square).RootElement))).EnsureSuccessStatusCode();
        (await organizer.Client.PostAsync($"api/plans/{planId}/map/tile-test", null)).EnsureSuccessStatusCode();
        await RowAsync(planId, $"Player {callsign}", callsign);
    }

    [Fact]
    public async Task Send_both_makes_two_Tracking_games_both_sent_by_the_organizer_who_owns_them()
    {
        (Person organizer, Guid eventId, Guid blufor, Guid opfor) = await EventAsync();
        _game.OwnerEmail = organizer.Email.ToLowerInvariant();
        await ReadyAsync(organizer, blufor, "BLUE1");

        // A side that is not ready stops BOTH: nothing reaches Tracking.
        HttpResponseMessage refused = await organizer.Client.PostAsJsonAsync(Route(eventId, "/send"), new { when = "now" });
        refused.StatusCode.Should().Be(HttpStatusCode.Conflict, await refused.Content.ReadAsStringAsync());
        (await refused.Content.ReadAsStringAsync()).Should().Contain("OPFOR");
        _f.TrackingApi.Requests.Should().NotContain(r => r.Method == "POST" && r.PathAndQuery == "/events");
        (await _f.DbAsync(db => db.SendJobs.CountAsync(j => j.FactionPlanId == blufor || j.FactionPlanId == opfor))).Should().Be(0);

        await ReadyAsync(organizer, opfor, "RED1");
        HttpResponseMessage res = await organizer.Client.PostAsJsonAsync(Route(eventId, "/send"), new { when = "now" });
        res.StatusCode.Should().Be(HttpStatusCode.Accepted, await res.Content.ReadAsStringAsync());
        (await res.JsonAsync()).EnumerateArray().Select(s => s.GetProperty("side").GetString()).Should().Equal("BLUFOR", "OPFOR");
        await SendFixture.SettleAsync(_f, TimeSpan.FromSeconds(60));

        var jobs = await _f.DbAsync(db => db.SendJobs.AsNoTracking().Where(j => j.FactionPlanId == blufor || j.FactionPlanId == opfor)
            .Select(j => new { j.FactionPlanId, j.SenderAccountId, j.State }).ToListAsync());
        jobs.Should().HaveCount(2);
        jobs.Should().OnlyContain(j => j.SenderAccountId == organizer.Id && j.State == SendJobState.Done);

        // Two games in Tracking, each made with the organizer's own token, with the organizer as its leader.
        _game.GameIds().Should().HaveCount(2);
        string[] secrets = _f.TrackingApi.Tokens!.All.Select(t => $"Bearer {t.Secret}").ToArray();
        _f.TrackingApi.Requests.Where(r => r.Method == "POST" && r.PathAndQuery == "/events")
            .Should().HaveCount(2).And.OnlyContain(r => secrets.Contains(r.Authorization));
        foreach (Guid game in _game.GameIds())
            _game.Roster(game).Should().Contain(r => r.Email == organizer.Email.ToLowerInvariant() && r.Role == "FactionLeader");

        JsonElement page = await organizer.Client.GetFromJsonAsync<JsonElement>(Route(eventId));
        page.GetProperty("sides").EnumerateArray().Select(s => s.GetProperty("send").GetString()).Should().Equal("inTracking", "inTracking");
        // Sent once: a second "Send both" is refused.
        (await organizer.Client.PostAsJsonAsync(Route(eventId, "/send"), new { when = "now" })).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }
}
