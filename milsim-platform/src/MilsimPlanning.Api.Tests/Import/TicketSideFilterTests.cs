using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Import;

/// <summary>
/// #1374: a ticket export says BLUFOR or OPFOR in its Team column, and the side calls itself something
/// else ("Wolf Acceptance Side", short name "WAS"). The filter matched the short name only, so the
/// 300-row export gave 0 rows, and "Change" then put all 136 OPFOR players on our roster.
///
/// <para>Through the real upload route, with a real side name. The library tests pass the filter
/// "BLUFOR" straight in, which is exactly the case that never fails.</para>
/// </summary>
public class TicketSideFilterTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    // The fixture: 300 rows, Team = BLUFOR on 164 and OPFOR on 136.
    private const int Rows = 300, Blufor = 164, Opfor = 136;

    private static string FixturePath(string name) => Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory, "..", "..", "..", "..", "MilsimPlanning.Import.Tests", "Fixtures", name));

    private static async Task<JsonElement> PreviewAsync(Person who, Guid planId, string fixture)
    {
        string path = FixturePath(fixture);
        File.Exists(path).Should().BeTrue($"the fixture {fixture} has to exist for this test to mean anything");

        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(await File.ReadAllBytesAsync(path));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Add(file, "file", fixture);

        using HttpResponseMessage res = await who.Client.PostAsync($"api/plans/{planId}/import/preview", content);
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static (int Source, int Kept) Counts(JsonElement preview)
    {
        JsonElement s = preview.GetProperty("summary");
        return (s.GetProperty("sourceRowCount").GetInt32(), s.GetProperty("afterSideFilter").GetInt32());
    }

    [Theory]
    [InlineData("kestrel-ridge-tickets.csv")]
    [InlineData("kestrel-ridge-tickets.xls")]
    public async Task A_side_with_its_own_short_name_keeps_the_BLUFOR_rows(string fixture)
    {
        // The production repro, 2026-12-09: "Import only rows where Team = WAS · 0 of 300 rows".
        (Person owner, Guid planId) = await _f.NewPlanAsync("Wolf Acceptance Side", confirmOwner: true, shortName: "WAS");

        JsonElement preview = await PreviewAsync(owner, planId, fixture);

        Counts(preview).Should().Be((Rows, Blufor), "a Planning side is BLUFOR unless its names say otherwise (C02)");
        preview.GetProperty("players").GetArrayLength().Should().Be(Blufor);
    }

    [Fact]
    public async Task The_short_name_still_matches_on_its_own()
    {
        // A positive control for the old rule: a Team column that says the short name keeps working.
        (Person owner, Guid planId) = await _f.NewPlanAsync("Wolf Acceptance Side", confirmOwner: true, shortName: "BLUFOR");

        Counts(await PreviewAsync(owner, planId, "kestrel-ridge-tickets.csv")).Should().Be((Rows, Blufor));
    }

    [Fact]
    public async Task A_side_that_plays_against_BLUFOR_keeps_the_OPFOR_rows()
    {
        /* The leader named the opponent BLUFOR, so this side is OPFOR. Adding BLUFOR to every plan
         * would put the other side's 164 players on this roster: the same bug, turned round. */
        (Person owner, Guid planId) = await _f.NewPlanAsync("Wolf Acceptance Side", confirmOwner: true, shortName: "WAS");
        await _f.DbAsync(async db =>
        {
            FactionPlan p = await db.FactionPlans.SingleAsync(x => x.Id == planId);
            p.OpforName = "Blue Force";
            return await db.SaveChangesAsync();
        });

        Counts(await PreviewAsync(owner, planId, "kestrel-ridge-tickets.csv")).Should().Be((Rows, Opfor));
    }

    [Fact]
    public async Task A_field_event_side_with_names_that_say_nothing_is_not_guessed()
    {
        /* Path B: a field makes two sides, BLUFOR and OPFOR, and the staff can rename both. Once
         * neither name says which side it is, either guess is wrong for one of the two plans. So the
         * filter keeps its own names only, and the leader sees 0 rows and the warning to press Change. */
        Person owner = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(owner.Client, owner.Email);
        HttpResponseMessage field = await owner.Client.PostAsJsonAsync("api/fields", new { name = "Cedar Hill Airsoft", location = "Bastrop, TX" });
        field.StatusCode.Should().Be(HttpStatusCode.Created, await field.Content.ReadAsStringAsync());
        Guid fieldId = (await field.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        HttpResponseMessage made = await owner.Client.PostAsJsonAsync($"api/fields/{fieldId}/events",
            new { name = "Winter Op 2027", startsOn = "2027-01-16", timeZone = "America/Chicago" });
        made.StatusCode.Should().Be(HttpStatusCode.Created, await made.Content.ReadAsStringAsync());
        Guid[] plans = (await made.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("planIds")
            .EnumerateArray().Select(x => x.GetGuid()).ToArray();
        plans.Should().HaveCount(2);

        // The template's two sides, before any rename: each keeps its own half of the file.
        Counts(await PreviewAsync(owner, plans[0], "kestrel-ridge-tickets.csv")).Should().Be((Rows, Blufor));
        Counts(await PreviewAsync(owner, plans[1], "kestrel-ridge-tickets.csv")).Should().Be((Rows, Opfor));

        await _f.DbAsync(async db =>
        {
            List<FactionPlan> sides = await db.FactionPlans.Where(p => plans.Contains(p.Id)).ToListAsync();
            FactionPlan a = sides.Single(p => p.Id == plans[0]), b = sides.Single(p => p.Id == plans[1]);
            (a.SideName, a.ShortName, a.OpforName) = ("Rangers", "RGR", "Cartel");
            (b.SideName, b.ShortName, b.OpforName) = ("Cartel", "CTL", "Rangers");
            return await db.SaveChangesAsync();
        });

        Counts(await PreviewAsync(owner, plans[1], "kestrel-ridge-tickets.csv")).Should().Be((Rows, 0));
    }
}
