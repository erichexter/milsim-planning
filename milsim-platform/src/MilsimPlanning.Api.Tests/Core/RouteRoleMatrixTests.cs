using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Core;

/// <summary>
/// Every plan route, walked by every role (#974).
///
/// WHY THIS EXISTS. The test that claimed this before was called
/// <c>A_stranger_gets_404_on_every_plan_route</c> and checked four routes out of fifty-three. It did
/// not fail; it simply could not see the other forty-nine. A test that cannot see the defect reports
/// success, and the name made it look covered.
///
/// SO THE ROUTES COME FROM THE APPLICATION, not from a list in this file. They are read out of
/// <see cref="EndpointDataSource"/>, which is the same routing table the server answers from, so a
/// route added tomorrow is covered the day it is added and nobody has to remember to add it here.
///
/// WHAT IT ASSERTS, AND WHY NOT A FULL TABLE. The role a route needs is decided inside the services
/// (<c>IPlanAccess.RequireAsync</c>), not declared on the endpoint, so a per-route expectation table
/// would be a second copy of the authorization rules living in the test project — and a second copy
/// drifts silently. Instead this asserts the properties that must hold for EVERY plan route whatever
/// it does:
///
///   * a stranger never succeeds anywhere, and is never told the plan exists;
///   * a player, squad leader or platoon leader never changes anything;
///   * no role ever provokes a 500, which is how a missing access check usually shows itself.
///
/// The per-area tests (PlanAccessTests, RosterImportTests, HierarchyTests, InfoSectionTests,
/// MapResourceTests, AnnouncementTests, RosterChangeRequestTests) keep covering what each role may
/// legitimately DO. This covers what no role may do, across the whole surface.
///
/// AND IT HAS A POSITIVE CONTROL. If the app were broken so that every route answered 404 to
/// everyone, the refusal tests above would all pass while proving nothing. So the owner walks the
/// same GET routes and has to succeed on them.
/// </summary>
public class RouteRoleMatrixTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    /// <summary>One callable route: the verb, the template, and a URL with the ids filled in.</summary>
    private sealed record Route(string Verb, string Template)
    {
        public bool Mutates => Verb is "POST" or "PUT" or "PATCH" or "DELETE";
        public override string ToString() => $"{Verb} {Template}";
    }

    /// <summary>
    /// Every plan-scoped route the server knows about: anything whose pattern carries a planId. Read
    /// from the live routing table rather than written down, so this cannot fall behind the app.
    /// </summary>
    private List<Route> PlanRoutes()
    {
        var source = _f.Services.GetRequiredService<EndpointDataSource>();
        var routes = new List<Route>();

        foreach (var endpoint in source.Endpoints.OfType<RouteEndpoint>())
        {
            string template = endpoint.RoutePattern.RawText ?? "";
            if (!template.Contains("{planId", StringComparison.OrdinalIgnoreCase)) continue;

            var verbs = endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.IHttpMethodMetadata>()?.HttpMethods
                        ?? new[] { "GET" };
            foreach (string verb in verbs) routes.Add(new Route(verb, template));
        }

        return routes.DistinctBy(r => r.ToString()).OrderBy(r => r.ToString()).ToList();
    }

    /// <summary>
    /// Fill a template in. The plan id is the real one; every other id is a value that exists nowhere,
    /// because the question is whether the caller is turned away for WHO THEY ARE rather than because
    /// the sub-resource is missing. A stranger must be refused before anything is looked up.
    /// </summary>
    private static string Url(Route r, Guid planId)
    {
        string url = r.Template;
        url = System.Text.RegularExpressions.Regex.Replace(url, @"\{planId[^}]*\}", planId.ToString(),
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        url = System.Text.RegularExpressions.Regex.Replace(url, @"\{[^}]*:guid[^}]*\}", Guid.NewGuid().ToString());
        url = System.Text.RegularExpressions.Regex.Replace(url, @"\{[^}]*:int[^}]*\}", "1");
        url = System.Text.RegularExpressions.Regex.Replace(url, @"\{[^}]*\}", "x");
        return url.TrimStart('/');
    }

    private static async Task<HttpResponseMessage> CallAsync(HttpClient c, Route r, Guid planId)
    {
        string url = Url(r, planId);
        // An empty object is a valid shape for every body this API takes; where it is not, the request
        // is refused for the body, which is still a refusal.
        var body = JsonContent.Create(new { });
        return r.Verb switch
        {
            "GET" => await c.GetAsync(url),
            "DELETE" => await c.DeleteAsync(url),
            "POST" => await c.PostAsync(url, body),
            "PUT" => await c.PutAsync(url, body),
            "PATCH" => await c.PatchAsync(url, body),
            _ => await c.SendAsync(new HttpRequestMessage(new HttpMethod(r.Verb), url) { Content = body }),
        };
    }

    /// <summary>
    /// The guard that makes the rest of this file mean anything: an empty loop passes every assertion
    /// inside it. If the enumeration ever returns nothing, or stops covering a controller, this fails
    /// rather than letting the other tests report a silent success.
    /// </summary>
    [Fact]
    public void The_route_list_comes_from_the_app_and_covers_every_plan_area()
    {
        List<Route> routes = PlanRoutes();

        /* 40 plan-scoped routes on master today. The floor is deliberately below that so adding or
         * removing one endpoint does not fail the build, while a broken enumeration -- which would
         * make every refusal test in this file pass without testing anything -- still does.
         *
         * (The 53 in the issue counts EVERY controller endpoint, including account, health and the
         * dev outbox. Only these carry a planId.) */
        routes.Should().HaveCountGreaterThanOrEqualTo(35,
            "a much smaller number means the enumeration broke, and every refusal test in this " +
            "file would then pass while testing nothing");

        // Every area of the plan surface has to appear. Named explicitly because losing one silently
        // is exactly how the old four-route test looked complete.
        foreach (string area in new[]
                 { "roster", "units", "info-sections", "map-resources", "announcements", "files", "change-requests" })
            routes.Should().Contain(r => r.Template.Contains(area, StringComparison.OrdinalIgnoreCase),
                $"plan routes under {area} must be in the matrix");

        routes.Should().Contain(r => r.Mutates, "the matrix must include routes that change things");
    }

    [Fact]
    public async Task A_stranger_never_succeeds_on_any_plan_route()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        Person stranger = await _f.PersonAsync();
        List<Route> routes = PlanRoutes();
        routes.Should().NotBeEmpty();

        var leaked = new List<string>();
        var crashed = new List<string>();

        foreach (Route r in routes)
        {
            HttpResponseMessage res = await CallAsync(stranger.Client, r, planId);

            if (res.IsSuccessStatusCode) leaked.Add($"{r} -> {(int)res.StatusCode}");
            if ((int)res.StatusCode >= 500) crashed.Add($"{r} -> {(int)res.StatusCode}");
        }

        crashed.Should().BeEmpty("a plan route must refuse a stranger, not fall over: " + string.Join("; ", crashed));
        leaked.Should().BeEmpty("a stranger has no role on this plan and must not get through anywhere: "
                                + string.Join("; ", leaked));

        // And the plan is not even acknowledged: 404, never 403, so plan ids cannot be probed.
        HttpResponseMessage root = await stranger.Client.GetAsync($"api/plans/{planId}");
        root.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// The control. Without it, an app that answered 404 to everybody would make every refusal test
    /// above pass while proving nothing at all.
    /// </summary>
    [Fact]
    public async Task An_owner_succeeds_where_the_stranger_was_refused()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        Person stranger = await _f.PersonAsync();

        // GET routes with no sub-resource id: the ones that should simply list something for an owner.
        /* GET routes that take only the plan id, minus the ones that answer about the CALLER's own
         * membership. An owner is staff, not a rostered player, so `my-assignment` correctly says
         * there is no assignment -- including it would make the control fail for a right reason and
         * teach us to loosen it, which is how controls stop controlling. */
        List<Route> listRoutes = PlanRoutes()
            .Where(r => r.Verb == "GET"
                        && r.Template.Count(c => c == '{') == 1
                        && !r.Template.Contains("/my-", StringComparison.OrdinalIgnoreCase))
            .ToList();

        listRoutes.Should().NotBeEmpty("there must be routes to run the control on");

        var ownerFailed = new List<string>();
        var strangerGotIn = new List<string>();

        foreach (Route r in listRoutes)
        {
            HttpResponseMessage asOwner = await CallAsync(owner.Client, r, planId);
            HttpResponseMessage asStranger = await CallAsync(stranger.Client, r, planId);

            if (!asOwner.IsSuccessStatusCode) ownerFailed.Add($"{r} -> {(int)asOwner.StatusCode}");
            if (asStranger.IsSuccessStatusCode) strangerGotIn.Add($"{r} -> {(int)asStranger.StatusCode}");
        }

        ownerFailed.Should().BeEmpty(
            "if the owner cannot read these either, the stranger's 404s prove nothing: "
            + string.Join("; ", ownerFailed));
        strangerGotIn.Should().BeEmpty(string.Join("; ", strangerGotIn));
    }

    [Theory]
    [InlineData(UnitRole.Player)]
    [InlineData(UnitRole.SquadLeader)]
    [InlineData(UnitRole.PlatoonLeader)]
    public async Task A_rostered_member_who_is_not_staff_changes_nothing(UnitRole unitRole)
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        (Person member, _) = await _f.NewPlayerAsync(planId, name: "Member", unit: unitRole);

        List<Route> mutating = PlanRoutes().Where(r => r.Mutates).ToList();
        mutating.Should().NotBeEmpty("a matrix with no mutating routes would prove nothing");

        var changed = new List<string>();
        var crashed = new List<string>();

        foreach (Route r in mutating)
        {
            HttpResponseMessage res = await CallAsync(member.Client, r, planId);
            if (res.IsSuccessStatusCode) changed.Add($"{r} -> {(int)res.StatusCode}");
            if ((int)res.StatusCode >= 500) crashed.Add($"{r} -> {(int)res.StatusCode}");
        }

        crashed.Should().BeEmpty($"a {unitRole} must be refused, not crash the route: " + string.Join("; ", crashed));
        changed.Should().BeEmpty(
            $"a {unitRole} is on the roster but is not staff, so nothing on the plan may change: "
            + string.Join("; ", changed));
    }

    /// <summary>
    /// A co-leader is staff and may change things, so the matrix must NOT refuse them everywhere —
    /// otherwise "nobody can do anything" would pass as security.
    /// </summary>
    [Fact]
    public async Task A_co_leader_is_not_locked_out()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        Person coLeader = await _f.NewCoLeaderAsync(planId);

        /* There is no GET on the roster route -- RosterController exposes validate and commit only --
         * so this asks for the units, which is the plan-scoped list a co-leader does read. I had it
         * asserting a route that does not exist, and the 404 looked like an authorization defect
         * until I read the controller. */
        (await coLeader.Client.GetAsync($"api/plans/{planId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await coLeader.Client.GetAsync($"api/plans/{planId}/units")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await coLeader.Client.PutAsJsonAsync($"api/plans/{planId}",
            new { eventName = "OP: KESTREL RIDGE II", sideName = "Task Force Raven" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
