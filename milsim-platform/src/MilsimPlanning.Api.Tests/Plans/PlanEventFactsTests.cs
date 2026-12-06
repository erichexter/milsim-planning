using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Plans;

/// <summary>
/// #993, board C01: the event facts a leader types in step 1 of "Plan my side".
/// </summary>
public class PlanEventFactsTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        _owner = await _f.PersonAsync();
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private async Task<HttpResponseMessage> CreateAsync(object body) =>
        await _owner.Client.PostAsJsonAsync("api/plans", body);

    private static object Facts(object? extra = null) => new
    {
        eventName = "OP: KESTREL RIDGE",
        sideName = "Task Force Raven",
        startsOn = "2099-12-12",
        endsOn = "2099-12-13",
        timeZone = "America/Chicago",
        fieldName = "Kestrel Ranch, Dripping Springs, TX",
    };

    [Fact]
    public async Task The_event_facts_are_stored_as_typed()
    {
        HttpResponseMessage res = await CreateAsync(new
        {
            eventName = "OP: KESTREL RIDGE",
            sideName = "Task Force Raven",
            startsOn = "2099-12-12",
            endsOn = "2099-12-13",
            timeZone = "America/Chicago",
            fieldName = "Kestrel Ranch, Dripping Springs, TX",
            eventSiteUrl = "https://kestrelranch.example/kestrel-ridge",
            startsAtTime = "09:00:00",
            endsAtTime = "13:00:00",
            gateOpensAtTime = "06:30:00",
        });

        res.StatusCode.Should().Be(HttpStatusCode.Created);
        Guid planId = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        FactionPlan plan = await _f.DbAsync(async db =>
            await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId));

        plan.EventName.Should().Be("OP: KESTREL RIDGE");
        plan.StartsOn.Should().Be(new DateOnly(2099, 12, 12));
        plan.FieldName.Should().Be("Kestrel Ranch, Dripping Springs, TX");
        plan.TimeZone.Should().Be("America/Chicago");
        plan.StartsAtTime.Should().Be(new TimeOnly(9, 0));
        plan.EndsAtTime.Should().Be(new TimeOnly(13, 0));
        plan.GateOpensAtTime.Should().Be(new TimeOnly(6, 30), "review 2 M11 asks C01 for a gate time");
    }

    [Fact]
    public async Task The_gate_time_is_optional()
    {
        // M11 says optional. A leader who does not know the gate time yet must still get a plan.
        HttpResponseMessage res = await CreateAsync(Facts());
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        Guid planId = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        FactionPlan plan = await _f.DbAsync(async db =>
            await db.FactionPlans.AsNoTracking().FirstAsync(p => p.Id == planId));
        plan.GateOpensAtTime.Should().BeNull();
    }

    [Fact]
    public async Task An_end_date_before_the_start_is_refused()
    {
        HttpResponseMessage res = await CreateAsync(new
        {
            eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven",
            startsOn = "2099-12-13", endsOn = "2099-12-12",
        });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadAsStringAsync()).Should().Contain("endsBeforeStart");
    }

    [Fact]
    public async Task A_one_day_game_that_ends_before_it_starts_is_refused()
    {
        /* The case a date-only check waves through, and the common one: most games are a single
         * day, so the dates match and only the times disagree. */
        HttpResponseMessage res = await CreateAsync(new
        {
            eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven",
            startsOn = "2099-12-12", endsOn = "2099-12-12",
            startsAtTime = "13:00:00", endsAtTime = "09:00:00",
        });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadAsStringAsync()).Should().Contain("endsBeforeStart");
    }

    [Fact]
    public async Task A_one_day_game_with_sensible_times_is_accepted()
    {
        // The control. Without it, "refuses every one-day game" would pass the test above.
        HttpResponseMessage res = await CreateAsync(new
        {
            eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven",
            startsOn = "2099-12-12", endsOn = "2099-12-12",
            startsAtTime = "09:00:00", endsAtTime = "17:00:00",
        });

        res.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_field_name_over_the_Tracking_cap_is_refused()
    {
        // 200 characters is Tracking's cap. A longer one would be cut on the send.
        HttpResponseMessage res = await CreateAsync(new
        {
            eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven",
            fieldName = new string('x', 201),
        });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadAsStringAsync()).Should().Contain("fieldNameTooLong",
            "the form marks one input of five, so the reason has to name it");
    }

    [Fact]
    public async Task A_field_name_at_exactly_the_cap_is_accepted()
    {
        // The boundary, from the other side, so an off-by-one shows up.
        HttpResponseMessage res = await CreateAsync(new
        {
            eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven",
            fieldName = new string('x', 200),
        });

        res.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task An_unknown_time_zone_is_refused()
    {
        HttpResponseMessage res = await CreateAsync(new
        {
            eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven",
            timeZone = "Mars/Olympus_Mons",
        });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadAsStringAsync()).Should().Contain("badTimeZone");
    }

    [Fact]
    public async Task The_event_name_and_the_side_name_are_both_required()
    {
        (await CreateAsync(new { sideName = "Task Force Raven" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CreateAsync(new { eventName = "OP: KESTREL RIDGE" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_times_come_back_on_the_plan()
    {
        // The form has to show what it saved, so the DTO must carry them.
        HttpResponseMessage created = await CreateAsync(new
        {
            eventName = "OP: KESTREL RIDGE", sideName = "Task Force Raven",
            startsOn = "2099-12-12", startsAtTime = "09:00:00", gateOpensAtTime = "06:30:00",
        });
        Guid planId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        JsonElement plan = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{planId}");
        plan.GetProperty("startsAtTime").GetString().Should().StartWith("09:00");
        plan.GetProperty("gateOpensAtTime").GetString().Should().StartWith("06:30");
    }
}
