using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Email;
using MilsimPlanning.Api.Tests.Fixtures;
using Resend;

namespace MilsimPlanning.Api.Tests.Announcements;

/// <summary>
/// CM1 (#1034): who an announcement is for, what happened to each address, and the draft a moved
/// date offers. Email never leaves the test: the host uses the fake email service, and the delivery
/// test runs the real Resend sender against a fake Resend endpoint.
/// </summary>
public class AnnouncementAudienceTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync(sideName: "Task Force Raven");
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private string P => $"api/plans/{_planId}/announcements";

    /// <summary>
    /// A held roster row, straight into the database: an account, and a row it claimed. Fast enough
    /// to make a hundred, which the batch test needs.
    /// </summary>
    private static async Task<string> HeldRowAsync(PlanningApiFactory f, Guid planId, string email,
        UnitRole unit = UnitRole.Player, Guid? squadId = null, RosterStatus status = RosterStatus.OnTheSide)
    {
        Guid id = Guid.NewGuid();
        await f.DbAsync(async db =>
        {
            db.Accounts.Add(new Account { Id = id, Email = email, CreatedAt = DateTimeOffset.UtcNow, LastSeenAt = DateTimeOffset.UtcNow });
            db.EventPlayers.Add(new EventPlayer
            {
                FactionPlanId = planId, Email = email, Name = email, AccountId = id, UnitRole = unit, SquadId = squadId, Status = status,
            });
            return await db.SaveChangesAsync();
        });
        return email;
    }

    /// <summary>The addresses the worker recorded for one announcement. Waits for the worker, which runs in the background.</summary>
    private async Task<List<EmailDelivery>> DeliveriesAsync(PlanningApiFactory f, Guid blastId, int expected)
    {
        for (int i = 0; i < 100; i++)
        {
            List<EmailDelivery> rows = await f.DbAsync(db => db.EmailDeliveries.AsNoTracking().Where(d => d.NotificationBlastId == blastId).ToListAsync());
            if (rows.Count >= expected) return rows;
            await Task.Delay(50);
        }
        throw new TimeoutException($"the worker wrote fewer than {expected} delivery rows");
    }

    private async Task<Guid> SendAsync(HttpClient c, string audience, string subject = "Gate moves to 06:30")
    {
        HttpResponseMessage res = await c.PostAsJsonAsync(P, new { subject, body = "Raven forms up at FOB North.", audience });
        res.StatusCode.Should().Be(HttpStatusCode.Accepted, await res.Content.ReadAsStringAsync());
        return (await res.JsonAsync()).GetProperty("blastId").GetGuid();
    }

    [Fact]
    public async Task Each_audience_emails_exactly_its_people()
    {
        Person coLeader = await _f.NewCoLeaderAsync(_planId);
        (_, Guid squadId) = await _f.AddUnitsAsync(_planId);
        string pl = await HeldRowAsync(_f, _planId, "pl@example.com", UnitRole.PlatoonLeader);
        string sl = await HeldRowAsync(_f, _planId, "sl@example.com", UnitRole.SquadLeader, squadId);
        string inSquad = await HeldRowAsync(_f, _planId, "in.squad@example.com", squadId: squadId);
        string loose = await HeldRowAsync(_f, _planId, "loose@example.com");
        await HeldRowAsync(_f, _planId, "waitlisted@example.com", status: RosterStatus.Waitlisted);
        await _f.AddRosterRowAsync(_planId, "pasted@example.com", "Pasted, never claimed");

        var expected = new Dictionary<string, string[]>
        {
            ["everyone"] = [pl, sl, inSquad, loose],
            ["leaders"] = [pl, sl, _owner.Email, coLeader.Email],
            ["coLeaders"] = [_owner.Email, coLeader.Email],
            ["notInSquad"] = [pl, loose],
        };

        // The compose card's counts are the counts a send then uses.
        JsonElement compose = await _owner.Client.GetFromJsonAsync<JsonElement>($"{P}/compose");
        JsonElement[] audiences = compose.GetProperty("audiences").EnumerateArray().ToArray();
        audiences.Should().HaveCount(4);
        audiences[0].GetProperty("label").GetString().Should().Be("Everyone on Task Force Raven");
        foreach (JsonElement a in audiences)
            a.GetProperty("emailCount").GetInt32().Should().Be(expected[a.GetProperty("key").GetString()!].Length, a.ToString());
        compose.GetProperty("noAccountYet").GetInt32().Should().Be(1, "the pasted row nobody claimed; the waitlisted one is not on the side");

        foreach ((string audience, string[] people) in expected)
        {
            Guid blast = await SendAsync(_owner.Client, audience, subject: audience);
            List<EmailDelivery> rows = await DeliveriesAsync(_f, blast, people.Length);
            rows.Select(r => r.ToAddress).Should().BeEquivalentTo(people.Select(e => e.ToLowerInvariant()), audience);
            (await _f.DbAsync(db => db.NotificationBlasts.SingleAsync(b => b.Id == blast))).Audience.Should().Be(audience);
        }

        _f.Email.Sent.Should().NotContain(m => m.To == "pasted@example.com" || m.To == "waitlisted@example.com");
    }

    [Fact]
    public async Task An_unknown_audience_is_refused_and_an_empty_one_emails_nobody()
    {
        HttpResponseMessage bad = await _owner.Client.PostAsJsonAsync(P, new { subject = "s", body = "b", audience = "opfor" });
        bad.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await bad.ReasonAsync()).Should().Be("badAudience");
        (await _f.DbAsync(db => db.NotificationBlasts.CountAsync(b => b.FactionPlanId == _planId))).Should().Be(0);

        // Nobody in it can be emailed: it is still listed, with no recipients.
        HttpResponseMessage nobody = await _owner.Client.PostAsJsonAsync(P, new { subject = "s", body = "b", audience = "notInSquad" });
        nobody.StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await nobody.JsonAsync()).GetProperty("recipientCount").GetInt32().Should().Be(0);
        JsonElement listed = (await _owner.Client.GetFromJsonAsync<JsonElement>(P)).EnumerateArray().Single();
        listed.GetProperty("sending").GetBoolean().Should().BeFalse("there is nothing to wait for");
    }

    /// <summary>
    /// Delivery results per recipient, through the REAL Resend sender against a fake Resend endpoint.
    /// 105 people is two batches of 100: the first is accepted, the second refused, so the result
    /// must name 100 delivered and 5 failed, each with its address.
    /// </summary>
    [Fact]
    public async Task Delivery_results_are_kept_per_recipient_through_a_fake_Resend()
    {
        var endpoint = new FakeResendEndpoint().Replies(HttpStatusCode.OK, HttpStatusCode.UnprocessableEntity);
        await using WebApplicationFactory<Program> host = _f.WithWebHostBuilder(b => b.ConfigureServices(services =>
        {
            services.RemoveAll<IEmailService>();
            services.AddScoped<IEmailService>(sp =>
            {
                var http = new HttpClient(endpoint) { BaseAddress = new Uri("https://api.resend.invalid/") };
                var client = new ResendClient(new StaticSnapshot(new ResendClientOptions { ApiToken = "re_test_not_used" }), http);
                return new ResendEmailService(client, sp.GetRequiredService<IConfiguration>(), NullLogger<ResendEmailService>.Instance, sp.GetRequiredService<TimeProvider>());
            });
        }));

        for (int i = 0; i < 105; i++) await HeldRowAsync(_f, _planId, $"p{i:000}@example.com");

        HttpClient web = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://localhost/plan/") });
        web.DefaultRequestHeaders.Authorization = _owner.Client.DefaultRequestHeaders.Authorization;
        HttpResponseMessage res = await web.PostAsJsonAsync(P, new { subject = "Comms published", body = "See the briefing." });
        res.StatusCode.Should().Be(HttpStatusCode.Accepted);
        Guid blast = (await res.JsonAsync()).GetProperty("blastId").GetGuid();

        await DeliveriesAsync(_f, blast, 105);
        endpoint.CallCount.Should().Be(2, "two batches of at most 100");

        JsonElement[] results = (await web.GetFromJsonAsync<JsonElement>($"{P}/{blast}/deliveries")).EnumerateArray().ToArray();
        results.Should().HaveCount(105);
        results.Count(r => r.GetProperty("status").GetString() == "sent").Should().Be(100);
        JsonElement[] failed = results.Where(r => r.GetProperty("status").GetString() == "failed").ToArray();
        failed.Should().HaveCount(5);
        failed.Should().OnlyContain(r => r.GetProperty("error").GetString()!.Length > 0);
        results.Take(5).Should().OnlyContain(r => r.GetProperty("status").GetString() == "failed", "failures come first");

        JsonElement listed = (await web.GetFromJsonAsync<JsonElement>(P)).EnumerateArray().Single(b => b.GetProperty("id").GetGuid() == blast);
        listed.GetProperty("delivered").GetInt32().Should().Be(100);
        listed.GetProperty("failed").GetInt32().Should().Be(5);
        listed.GetProperty("sending").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task A_date_move_offers_a_draft_until_something_is_sent()
    {
        object Facts(string starts, string ends, string? gate = null, string eventName = "OP: KESTREL RIDGE") =>
            new { eventName, sideName = "Task Force Raven", startsOn = starts, endsOn = ends, gateOpensAtTime = gate };

        (await _owner.Client.PutAsJsonAsync($"api/plans/{_planId}", Facts("2026-12-12", "2026-12-13", "07:00"))).EnsureSuccessStatusCode();
        await HeldRowAsync(_f, _planId, "viper@example.com");
        await SendAsync(_owner.Client, "everyone", "Dates are set");

        // Control: a change that is not a date or time offers nothing.
        (await _owner.Client.PutAsJsonAsync($"api/plans/{_planId}", Facts("2026-12-12", "2026-12-13", "07:00", "OP: KESTREL RIDGE II"))).EnsureSuccessStatusCode();
        (await _owner.Client.GetFromJsonAsync<JsonElement>($"{P}/compose")).GetProperty("factsDraft").ValueKind.Should().Be(JsonValueKind.Null);

        _f.Clock.Advance(TimeSpan.FromMinutes(5));
        (await _owner.Client.PutAsJsonAsync($"api/plans/{_planId}", Facts("2026-12-12", "2026-12-13", "06:30", "OP: KESTREL RIDGE II"))).EnsureSuccessStatusCode();
        JsonElement draft = (await _owner.Client.GetFromJsonAsync<JsonElement>($"{P}/compose")).GetProperty("factsDraft");
        draft.ValueKind.Should().Be(JsonValueKind.Object);
        draft.GetProperty("body").GetString().Should().Contain("Was: Sat Dec 12, 2026 – Sun Dec 13, 2026, gate 07:00")
            .And.Contain("Now: Sat Dec 12, 2026 – Sun Dec 13, 2026, gate 06:30");

        _f.Clock.Advance(TimeSpan.FromMinutes(5));
        await SendAsync(_owner.Client, "everyone", "Gate moves to 06:30");
        (await _owner.Client.GetFromJsonAsync<JsonElement>($"{P}/compose")).GetProperty("factsDraft").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Compose_and_delivery_results_are_staff_only()
    {
        await HeldRowAsync(_f, _planId, "viper@example.com");
        Guid blast = await SendAsync(_owner.Client, "everyone");
        (Person player, _) = await _f.NewPlayerAsync(_planId);
        Person stranger = await _f.PersonAsync();
        (Person otherOwner, Guid otherPlan) = await _f.NewPlanAsync();

        (await _owner.Client.GetAsync($"{P}/compose")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _owner.Client.GetAsync($"{P}/{blast}/deliveries")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await player.Client.GetAsync($"{P}/compose")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await player.Client.GetAsync($"{P}/{blast}/deliveries")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await stranger.Client.GetAsync($"{P}/{blast}/deliveries")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        // Another plan's leader, asking through their own plan for this plan's announcement.
        (await otherOwner.Client.GetAsync($"api/plans/{otherPlan}/announcements/{blast}/deliveries")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        // Players still read the log itself.
        (await player.Client.GetAsync(P)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>
    /// A player reads only what was sent to them (Wolf, review of #1157). Each reader is made the real
    /// way, so their role comes from the same per-plan policy the route uses. The subjects are counted
    /// per reader, so a list that came back empty cannot pass.
    /// </summary>
    [Fact]
    public async Task Each_reader_sees_only_the_announcements_sent_to_them()
    {
        Person coLeader = await _f.NewCoLeaderAsync(_planId);
        (_, Guid squadId) = await _f.AddUnitsAsync(_planId);
        (Person squadLeader, Guid slRow) = await _f.NewPlayerAsync(_planId, "Squad Leader", unit: UnitRole.SquadLeader);
        (Person inSquad, Guid inRow) = await _f.NewPlayerAsync(_planId, "In a squad");
        (Person loose, _) = await _f.NewPlayerAsync(_planId, "Not in a squad");
        await _f.DbAsync(db => db.EventPlayers.Where(p => p.Id == slRow || p.Id == inRow)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.SquadId, squadId)));

        foreach (string audience in new[] { "everyone", "leaders", "coLeaders", "notInSquad" })
            await SendAsync(_owner.Client, audience, subject: $"to {audience}");

        async Task<JsonElement[]> Read(Person who) => (await who.Client.GetFromJsonAsync<JsonElement>(P)).EnumerateArray().ToArray();
        static string[] Subjects(JsonElement[] list) => list.Select(b => b.GetProperty("subject").GetString()!).ToArray();

        JsonElement[] staffView = await Read(coLeader);
        Subjects(staffView).Should().BeEquivalentTo("to everyone", "to leaders", "to coLeaders", "to notInSquad");
        staffView.Should().OnlyContain(b => b.GetProperty("delivered").ValueKind == JsonValueKind.Number, "staff see the delivery counts");

        Subjects(await Read(squadLeader)).Should().BeEquivalentTo("to everyone", "to leaders");
        Subjects(await Read(loose)).Should().BeEquivalentTo("to everyone", "to notInSquad");

        JsonElement[] playerView = await Read(inSquad);
        Subjects(playerView).Should().BeEquivalentTo("to everyone");
        playerView[0].GetProperty("body").GetString().Should().Be("Raven forms up at FOB North.");
        foreach (string field in new[] { "delivered", "failed", "recipientCount" })
            playerView[0].GetProperty(field).ValueKind.Should().Be(JsonValueKind.Null, $"{field} is for staff only");
    }

    private sealed class StaticSnapshot(ResendClientOptions value) : IOptionsSnapshot<ResendClientOptions>
    {
        public ResendClientOptions Value => value;
        public ResendClientOptions Get(string? name) => value;
    }
}
