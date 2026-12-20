using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Recruiting;

/// <summary>
/// #1382: a new player joins by link, confirms the email, and the join finishes. The name, callsign and
/// team they typed must reach the roster row and the leader's roster view. The web part (the confirm page
/// carries the details) is in web/src/pages/__tests__/JoinConfirmFlow.test.tsx. This is the API part.
/// </summary>
public class JoinDetailsTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync(confirmOwner: true);
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private async Task<string> OpenLinkAsync(bool approve)
    {
        HttpResponseMessage res = await _owner.Client.PostAsync($"api/plans/{_planId}/recruiting/link", null);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        (await _owner.Client.PatchAsJsonAsync($"api/plans/{_planId}/recruiting/settings", new { approveOffListJoins = approve }))
            .EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("slug").GetString()!;
    }

    private async Task<JsonElement> LeaderRowAsync(string email)
    {
        JsonElement page = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/roster?perPage=200");
        return page.GetProperty("players").EnumerateArray().Single(p => p.GetProperty("email").GetString() == email);
    }

    [Fact]
    public async Task The_name_callsign_and_team_typed_before_the_code_reach_the_leaders_roster()
    {
        string slug = await OpenLinkAsync(approve: false);
        Person p = await _f.PersonAsync();
        var details = new { name = "Wolf Foxtrot", callsign = "WFOX", team = "Foxtrot Rangers" };

        // P01: the first try is refused, because the email is not confirmed yet. This is correct.
        HttpResponseMessage first = await p.Client.PostAsJsonAsync($"api/join/{slug}", details);
        first.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await first.Content.ReadAsStringAsync()).Should().Contain("emailNotConfirmed");

        // P02b: the code, then the join again with the details the confirm page carried.
        await _f.ConfirmEmailAsync(p.Client, p.Email);
        (await p.Client.PostAsJsonAsync($"api/join/{slug}", details)).StatusCode.Should().Be(HttpStatusCode.OK);

        JsonElement row = await LeaderRowAsync(p.Email);
        row.GetProperty("name").GetString().Should().Be("Wolf Foxtrot");
        row.GetProperty("callsign").GetString().Should().Be("WFOX");
        row.GetProperty("team").GetString().Should().Be("Foxtrot Rangers");
    }

    [Fact]
    public async Task An_empty_body_still_joins_with_the_email_as_the_name()
    {
        // The control, and the old fallback: a confirm page with nothing kept still binds the person.
        string slug = await OpenLinkAsync(approve: false);
        Person p = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(p.Client, p.Email);
        (await p.Client.PostAsJsonAsync($"api/join/{slug}", new { })).StatusCode.Should().Be(HttpStatusCode.OK);

        JsonElement row = await LeaderRowAsync(p.Email);
        row.GetProperty("name").GetString().Should().Be(p.Email);
        row.GetProperty("callsign").ValueKind.Should().Be(JsonValueKind.Null);
        row.GetProperty("team").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task A_team_longer_than_the_sign_up_limit_is_refused_with_a_reason()
    {
        string slug = await OpenLinkAsync(approve: false);
        Person p = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(p.Client, p.Email);
        HttpResponseMessage res = await p.Client.PostAsJsonAsync($"api/join/{slug}",
            new { name = "Wolf Foxtrot", callsign = "WFOX", team = new string('x', 101) });
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadAsStringAsync()).Should().Contain("teamTooLong");
    }

    /// <summary>Built-in diagnostics: the new row logs codes and yes/no flags, never the name, callsign or email.</summary>
    [Fact]
    public async Task The_join_logs_codes_without_the_personal_details()
    {
        string slug = await OpenLinkAsync(approve: false);
        Person p = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(p.Client, p.Email);
        (await p.Client.PostAsJsonAsync($"api/join/{slug}", new { name = "Quillon Vantrell", callsign = "QVXZ", team = "Zyx Brigade" }))
            .EnsureSuccessStatusCode();

        string all = string.Join("\n", _f.Logs.Lines);
        all.Should().Contain($"join.rowAdded plan={_planId} status=OnTheSide name=True callsign=True team=True");
        all.Should().NotContain("Quillon").And.NotContain("QVXZ").And.NotContain("Zyx Brigade").And.NotContain(p.Email);
    }

    /// <summary>
    /// #1401: the waitlist of a full side goes through the same join form. The row is Waitlisted, and it keeps the
    /// name, callsign and team; the leader sees them, not the email.
    /// </summary>
    [Fact]
    public async Task A_waitlist_join_keeps_the_name_callsign_and_team()
    {
        string slug = await OpenLinkAsync(approve: false);
        (await _owner.Client.PatchAsJsonAsync($"api/plans/{_planId}/recruiting/settings", new { cap = 1, waitlistWhenFull = true }))
            .EnsureSuccessStatusCode();
        await _f.AddRosterRowAsync(_planId, "first.in@example.com", "First In", "FIRST");

        Person p = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(p.Client, p.Email);
        HttpResponseMessage res = await p.Client.PostAsJsonAsync($"api/join/{slug}",
            new { name = "Wolf Foxtrot", callsign = "WFOX", team = "Foxtrot Rangers" });
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        JsonElement row = await LeaderRowAsync(p.Email);
        row.GetProperty("status").GetString().Should().Be("Waitlisted");
        row.GetProperty("name").GetString().Should().Be("Wolf Foxtrot");
        row.GetProperty("callsign").GetString().Should().Be("WFOX");
        row.GetProperty("team").GetString().Should().Be("Foxtrot Rangers");
    }
}
