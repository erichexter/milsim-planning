using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MilsimPlanning.Api.Data;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Fields;

/// <summary>
/// The field page, K00 (#1087): map, rules, waiver link, field staff, a transferable owner, and the
/// events held at the field.
/// </summary>
public class FieldTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private static readonly double[][] Ring =
        [[-97.8, 30.25], [-97.784, 30.25], [-97.784, 30.264], [-97.8, 30.264], [-97.8, 30.25]];

    private async Task<(Person Owner, Guid FieldId)> NewFieldAsync()
    {
        Person owner = await _f.PersonAsync();
        HttpResponseMessage res = await owner.Client.PostAsJsonAsync("api/fields", new { name = "Cedar Hill Airsoft", location = "Bastrop, TX" });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return (owner, (await res.JsonAsync()).GetProperty("id").GetGuid());
    }

    private async Task<Person> AddStaffAsync(Person owner, Guid fieldId)
    {
        Person p = await _f.PersonAsync();
        (await owner.Client.PostAsJsonAsync($"api/fields/{fieldId}/staff", new { email = p.Email }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        return p;
    }

    private Task<List<(Guid AccountId, FieldRole Role)>> RolesAsync(Guid fieldId) =>
        _f.DbAsync(async db => (await db.FieldStaff.Where(s => s.FieldId == fieldId).ToListAsync())
            .Select(s => (s.AccountId, s.Role)).ToList());

    // ── Access ────────────────────────────────────────────────────────────────────────────────

    /// <summary>Every field route, with a body that would pass validation. Ids are real.</summary>
    private static (string Verb, string Path, object? Body)[] Calls(Guid fieldId, Guid staffId, Guid planId) =>
    [
        ("GET", $"api/fields/{fieldId}", null),
        ("PUT", $"api/fields/{fieldId}", new { name = "Cedar Hill Airsoft", fpsLimits = "AEG 400" }),
        ("PUT", $"api/fields/{fieldId}/map", new { planId }),
        ("POST", $"api/fields/{fieldId}/staff", new { email = "nobody-new@example.com" }),
        ("DELETE", $"api/fields/{fieldId}/staff/{staffId}", null),
        ("POST", $"api/fields/{fieldId}/staff/{staffId}/ownership", null),
        ("GET", $"api/fields/{fieldId}/events/sources", null),
        ("POST", $"api/fields/{fieldId}/events", new { startsOn = "2027-01-16" }),
    ];

    private static Task<HttpResponseMessage> SendAsync(HttpClient c, string verb, string path, object? body) =>
        c.SendAsync(new HttpRequestMessage(new HttpMethod(verb), path)
        {
            Content = body is null ? null : JsonContent.Create(body),
        });

    [Fact]
    public async Task A_stranger_gets_404_on_every_field_route()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        Person sam = await AddStaffAsync(owner, fieldId);
        Person stranger = await _f.PersonAsync();
        (_, Guid strangersPlan) = await NewPlanLedByAsync(stranger);

        /* COMPLETENESS GUARD: the list above must name every field route the server has, so a route
         * added later cannot skip this test. Read from the routing table the server answers from. */
        int routes = _f.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Count(e => e.RoutePattern.RawText?.StartsWith("api/fields/{fieldId", StringComparison.OrdinalIgnoreCase) == true);
        var calls = Calls(fieldId, sam.Id, strangersPlan);
        calls.Length.Should().Be(routes, "every route under api/fields/{fieldId} is walked");
        routes.Should().BeGreaterThanOrEqualTo(8);

        foreach ((string verb, string path, object? body) in calls)
            (await SendAsync(stranger.Client, verb, path, body)).StatusCode
                .Should().Be(HttpStatusCode.NotFound, $"{verb} {path} must not tell a stranger the field exists");

        // CONTROL: the owner reads the same field.
        (await owner.Client.GetAsync($"api/fields/{fieldId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        // And the stranger's own list does not name it.
        JsonElement mine = await stranger.Client.GetFromJsonAsync<JsonElement>("api/fields");
        mine.GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Staff_edit_the_rules_but_only_the_owner_changes_the_staff()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        Person sam = await AddStaffAsync(owner, fieldId);
        Person other = await _f.PersonAsync();

        HttpResponseMessage edit = await sam.Client.PutAsJsonAsync($"api/fields/{fieldId}",
            new { name = "Cedar Hill Airsoft", location = "Bastrop, TX", fpsLimits = "AEG 400 · DMR 450, 30 m", eyeProtection = "Full seal, ANSI Z87.1+" });
        edit.StatusCode.Should().Be(HttpStatusCode.OK, "K00: staff can run events");
        (await edit.JsonAsync()).GetProperty("fpsLimits").GetString().Should().Be("AEG 400 · DMR 450, 30 m");

        (await sam.Client.PostAsJsonAsync($"api/fields/{fieldId}/staff", new { email = other.Email }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await sam.Client.PostAsync($"api/fields/{fieldId}/staff/{sam.Id}/ownership", null))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await sam.Client.DeleteAsync($"api/fields/{fieldId}/staff/{owner.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // CONTROL: the owner can add the same person.
        (await owner.Client.PostAsJsonAsync($"api/fields/{fieldId}/staff", new { email = other.Email }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_page_lists_the_owner_first_by_name_and_never_shows_an_address()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        Person sam = await AddStaffAsync(owner, fieldId);

        JsonElement view = await sam.Client.GetFromJsonAsync<JsonElement>($"api/fields/{fieldId}");
        JsonElement staff = view.GetProperty("staff");
        staff.GetArrayLength().Should().Be(2);
        staff[0].GetProperty("role").GetString().Should().Be("owner");
        staff[0].GetProperty("accountId").GetGuid().Should().Be(owner.Id);
        staff[1].GetProperty("role").GetString().Should().Be("staff");
        staff[0].TryGetProperty("email", out _).Should().BeFalse("staff do not need each other's address");
        view.GetProperty("role").GetString().Should().Be("staff");
    }

    [Fact]
    public async Task Adding_somebody_with_no_account_says_so()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        HttpResponseMessage res = await owner.Client.PostAsJsonAsync($"api/fields/{fieldId}/staff", new { email = "not-signed-up@example.com" });
        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await res.ReasonAsync()).Should().Be("noAccount");
    }

    // ── Owner transfer ────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Transferring_the_field_swaps_both_roles_at_once()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        Person sam = await AddStaffAsync(owner, fieldId);

        (await owner.Client.PostAsync($"api/fields/{fieldId}/staff/{sam.Id}/ownership", null))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var roles = await RolesAsync(fieldId);
        roles.Single(r => r.AccountId == sam.Id).Role.Should().Be(FieldRole.Owner);
        roles.Single(r => r.AccountId == owner.Id).Role.Should().Be(FieldRole.Staff, "the old owner stays on the staff");
        roles.Count(r => r.Role == FieldRole.Owner).Should().Be(1);

        // The new owner now holds the owner's powers, and the old one does not.
        Person next = await _f.PersonAsync();
        (await owner.Client.PostAsJsonAsync($"api/fields/{fieldId}/staff", new { email = next.Email }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await sam.Client.PostAsJsonAsync($"api/fields/{fieldId}/staff", new { email = next.Email }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_field_goes_only_to_somebody_on_its_staff()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        Person stranger = await _f.PersonAsync();

        HttpResponseMessage res = await owner.Client.PostAsync($"api/fields/{fieldId}/staff/{stranger.Id}/ownership", null);
        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await res.ReasonAsync()).Should().Be("noSuchStaff");
        (await RolesAsync(fieldId)).Single(r => r.Role == FieldRole.Owner).AccountId.Should().Be(owner.Id);
    }

    [Fact]
    public async Task Nobody_can_remove_the_owner()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        Person sam = await AddStaffAsync(owner, fieldId);

        HttpResponseMessage res = await owner.Client.DeleteAsync($"api/fields/{fieldId}/staff/{owner.Id}");
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.ReasonAsync()).Should().Be("cannotRemoveOwner");

        // CONTROL: the owner can remove a staff member.
        (await owner.Client.DeleteAsync($"api/fields/{fieldId}/staff/{sam.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    // ── The waiver is a link only ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_waiver_is_stored_as_a_link()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();

        JsonElement view = await (await owner.Client.PutAsJsonAsync($"api/fields/{fieldId}",
            new { name = "Cedar Hill Airsoft", waiverUrl = "cedarhill.example/waiver" })).JsonAsync();
        view.GetProperty("waiverUrl").GetString().Should().Be("https://cedarhill.example/waiver");

        HttpResponseMessage bad = await owner.Client.PutAsJsonAsync($"api/fields/{fieldId}",
            new { name = "Cedar Hill Airsoft", waiverUrl = "javascript:alert(1)" });
        bad.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await bad.ReasonAsync()).Should().Be("badWaiverUrl");
    }

    [Fact]
    public void No_waiver_acceptance_is_stored()
    {
        /* README Q22 and K00: "the waiver is a link only, with no recorded acceptance". The field
         * signs players in at its gate. This reads the database model, so a column such as
         * EventPlayer.WaiverAcceptedAt or a WaiverSignature table turns it red. Field.WaiverUrl is
         * the one waiver column allowed. The model is built without a server, so the scan does not
         * depend on the migrations being in step. */
        using AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=unused").Options);
        var entities = db.Model.GetEntityTypes().ToList();
        entities.Count.Should().BeGreaterThan(20, "the scan must see the whole model, not an empty one");

        var names = entities.SelectMany(e => e.GetProperties().Select(p => $"{e.ClrType.Name}.{p.Name}").Append(e.ClrType.Name)).ToList();
        names.Should().Contain("Field.WaiverUrl", "the control: the scan sees the column that is allowed");

        string[] words = ["waiver", "consent", "signature"];
        names.Where(n => words.Any(w => n.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .Should().Equal(["Field.WaiverUrl"], "the waiver is a link and BLUFOR records no acceptance");
    }

    [Fact]
    public void No_route_records_a_waiver()
    {
        var routes = _f.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        routes.Should().Contain(e => e.RoutePattern.RawText == "api/fields/{fieldId:guid}", "the control: the scan sees the field routes");
        routes.Where(e => e.RoutePattern.RawText?.Contains("waiver", StringComparison.OrdinalIgnoreCase) == true)
            .Should().BeEmpty();
    }

    // ── Events at the field, and the map they reuse ───────────────────────────────────────────

    private static async Task<(Person Owner, Guid PlanId)> NewPlanLedByAsync(Person who, Guid? fieldId = null, string eventName = "Winter Op 2026")
    {
        HttpResponseMessage res = await who.Client.PostAsJsonAsync("api/plans",
            new { eventName, sideName = "BLUFOR", startsOn = "2026-01-17", fieldId });
        res.StatusCode.Should().Be(HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (who, (await res.JsonAsync()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task An_event_led_by_staff_keeps_its_map_as_the_field_map_and_the_next_event_starts_with_it()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        (_, Guid lastYear) = await NewPlanLedByAsync(owner, fieldId);
        (await owner.Client.PutAsJsonAsync($"api/plans/{lastYear}/map/boundary", new { type = "Polygon", coordinates = new[] { Ring } }))
            .EnsureSuccessStatusCode();

        JsonElement view = await (await owner.Client.PutAsJsonAsync($"api/fields/{fieldId}/map", new { planId = lastYear })).JsonAsync();
        view.GetProperty("map").GetProperty("points").GetInt32().Should().Be(4);
        view.GetProperty("map").GetProperty("basemap").GetString().Should().Be("Satellite");

        (_, Guid thisYear) = await NewPlanLedByAsync(owner, fieldId, "Winter Op 2027");
        string? ao = await _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == thisYear).Select(p => p.AoBoundaryGeoJson).FirstAsync());
        ao.Should().NotBeNull("K00: the map is reused by every event here");

        JsonElement events = (await owner.Client.GetFromJsonAsync<JsonElement>($"api/fields/{fieldId}")).GetProperty("events");
        events.EnumerateArray().Select(e => e.GetProperty("planId").GetGuid()).Should().BeEquivalentTo([lastYear, thisYear]);
    }

    [Fact]
    public async Task Only_field_staff_can_start_an_event_at_the_field()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        Person stranger = await _f.PersonAsync();

        HttpResponseMessage res = await stranger.Client.PostAsJsonAsync("api/plans",
            new { eventName = "Not theirs", sideName = "BLUFOR", fieldId });
        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await res.ReasonAsync()).Should().Be("noSuchField");
        (await _f.DbAsync(db => db.FactionPlans.AnyAsync(p => p.FieldId == fieldId))).Should().BeFalse();

        // CONTROL: the field's staff can.
        Person sam = await AddStaffAsync(owner, fieldId);
        await NewPlanLedByAsync(sam, fieldId);
        (await _f.DbAsync(db => db.FactionPlans.CountAsync(p => p.FieldId == fieldId))).Should().Be(1);
    }

    [Fact]
    public async Task Staff_cannot_take_the_map_of_a_side_they_do_not_lead()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        Person sam = await AddStaffAsync(owner, fieldId);
        (_, Guid ownersPlan) = await NewPlanLedByAsync(owner, fieldId);
        (await owner.Client.PutAsJsonAsync($"api/plans/{ownersPlan}/map/boundary", new { type = "Polygon", coordinates = new[] { Ring } }))
            .EnsureSuccessStatusCode();

        (await sam.Client.PutAsJsonAsync($"api/fields/{fieldId}/map", new { planId = ownersPlan }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound, "Sam is not on that side, so its map is not his to read");

        // CONTROL: the plan's leader can.
        (await owner.Client.PutAsJsonAsync($"api/fields/{fieldId}/map", new { planId = ownersPlan }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_events_list_counts_players_and_says_which_plans_you_can_open()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        Person sam = await AddStaffAsync(owner, fieldId);
        (_, Guid planId) = await NewPlanLedByAsync(owner, fieldId);
        await _f.NewPlayerAsync(planId);

        JsonElement asOwner = (await owner.Client.GetFromJsonAsync<JsonElement>($"api/fields/{fieldId}")).GetProperty("events")[0];
        asOwner.GetProperty("players").GetInt32().Should().Be(1);
        asOwner.GetProperty("canOpen").GetBoolean().Should().BeTrue();

        JsonElement asSam = (await sam.Client.GetFromJsonAsync<JsonElement>($"api/fields/{fieldId}")).GetProperty("events")[0];
        asSam.GetProperty("canOpen").GetBoolean().Should().BeFalse("field staff have no role on the plan itself");
        asSam.TryGetProperty("players", out _).Should().BeTrue();
    }

    // ── Account deletion ──────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Deleting_the_owners_account_hands_the_field_to_the_staff()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        Person sam = await AddStaffAsync(owner, fieldId);

        (await owner.Client.DeleteAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var roles = await RolesAsync(fieldId);
        roles.Should().ContainSingle().Which.Should().Be((sam.Id, FieldRole.Owner));
    }

    [Fact]
    public async Task A_field_with_no_other_staff_goes_with_the_account_and_its_events_stay()
    {
        (Person owner, Guid fieldId) = await NewFieldAsync();
        (_, Guid planId) = await NewPlanLedByAsync(owner, fieldId);
        Person co = await _f.NewCoLeaderAsync(planId);   // so the plan itself survives the owner

        (await owner.Client.DeleteAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await _f.DbAsync(db => db.Fields.AnyAsync(f => f.Id == fieldId))).Should().BeFalse();
        Guid? left = await _f.DbAsync(db => db.FactionPlans.Where(p => p.Id == planId).Select(p => p.FieldId).FirstAsync());
        left.Should().BeNull();
        co.Should().NotBeNull();
    }
}
