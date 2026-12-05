using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Roster;

/// <summary>
/// CSV roster import (ROST-01..05, R03/R04) on the per-plan policy. The old RosterController had no event
/// check at all (a global "faction commander" role was enough for any event); these tests pin the fix.
/// </summary>
public class RosterImportTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    private static HttpContent Csv(string csv, string fileName = "roster.csv")
    {
        var bytes = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        bytes.Headers.ContentType = MediaTypeHeaderValue.Parse("text/csv");
        return new MultipartFormDataContent { { bytes, "file", fileName } };
    }

    private Task<HttpResponseMessage> Validate(HttpClient c, string csv, Guid? planId = null) =>
        c.PostAsync($"api/plans/{planId ?? _planId}/roster/validate", Csv(csv));

    private Task<HttpResponseMessage> Commit(HttpClient c, string csv, Guid? planId = null) =>
        c.PostAsync($"api/plans/{planId ?? _planId}/roster/commit", Csv(csv));

    private Task<int> RowCountAsync(Guid planId) => _f.DbAsync(db => db.EventPlayers.CountAsync(p => p.FactionPlanId == planId));

    private const string OneRow = "name,email,callsign,team\nJohn Smith,john@test.com,GHOST,Alpha";

    // ── Validate ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_valid_csv_has_no_errors()
    {
        HttpResponseMessage res = await Validate(_owner.Client, OneRow);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement r = await res.JsonAsync();
        r.GetProperty("errorCount").GetInt32().Should().Be(0);
        r.GetProperty("validCount").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Every_bad_row_is_reported_and_nothing_is_written()
    {
        string csv = "name,email,callsign,team\n,invalid-email,,Alpha\nBob,,GHOST,Bravo\nAl,al@test.com,,\nAl Two,AL@test.com,X,";
        JsonElement r = await (await Validate(_owner.Client, csv)).JsonAsync();

        var errors = r.GetProperty("errors").EnumerateArray()
            .Select(e => (Row: e.GetProperty("row").GetInt32(), Field: e.GetProperty("field").GetString(), Severity: e.GetProperty("severity").GetInt32()))
            .ToList();
        errors.Should().Contain((2, "email", 0)).And.Contain((2, "name", 0)).And.Contain((3, "email", 0));
        errors.Should().Contain((5, "email", 0), "the email differs only in case from row 4");
        errors.Should().Contain((4, "callsign", 1), "a missing callsign is a warning, not an error");
        r.GetProperty("validCount").GetInt32().Should().Be(1);
        (await RowCountAsync(_planId)).Should().Be(0);
    }

    [Fact]
    public async Task A_missing_column_is_one_fatal_error()
    {
        JsonElement r = await (await Validate(_owner.Client, "name,callsign\nJohn,GHOST")).JsonAsync();
        r.GetProperty("fatalError").GetString().Should().Contain("email");
    }

    [Fact]
    public async Task Only_csv_files_are_accepted()
    {
        HttpResponseMessage res = await _owner.Client.PostAsync($"api/plans/{_planId}/roster/validate", Csv(OneRow, "roster.xlsx"));
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.ReasonAsync()).Should().Be("notCsv");
    }

    // ── Commit ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task Commit_adds_new_players_and_reports_counts()
    {
        HttpResponseMessage res = await Commit(_owner.Client, "name,email,callsign,team\nJohn Smith, John@Test.com ,GHOST,Alpha\nKai Lund,kai@test.com,,");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement r = await res.JsonAsync();
        r.GetProperty("added").GetInt32().Should().Be(2);
        r.GetProperty("updated").GetInt32().Should().Be(0);

        var john = await _f.DbAsync(db => db.EventPlayers.SingleAsync(p => p.FactionPlanId == _planId && p.Email == "john@test.com"));
        john.Name.Should().Be("John Smith");
        john.Callsign.Should().Be("GHOST");
        john.TeamAffiliation.Should().Be("Alpha");
        var log = await _f.DbAsync(db => db.PlanActivities.Where(a => a.FactionPlanId == _planId && a.Action == "roster.imported").ToListAsync());
        log.Should().ContainSingle().Which.Detail.Should().Be("added 2, updated 0");
    }

    [Fact]
    public async Task Reimport_updates_csv_fields_but_keeps_the_unit_and_role()
    {
        await Commit(_owner.Client, "name,email,callsign,team\nJohn Smith,john@test.com,OLD,Alpha");
        (Guid platoonId, Guid squadId) = await _f.AddUnitsAsync(_planId);
        await _f.DbAsync(db => db.EventPlayers.Where(p => p.FactionPlanId == _planId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.SquadId, squadId).SetProperty(p => p.PlatoonId, platoonId).SetProperty(p => p.Role, "Medic")));

        JsonElement r = await (await Commit(_owner.Client, "name,email,callsign,team\nJohn Smith Updated,john@test.com,GHOST,Alpha")).JsonAsync();
        r.GetProperty("added").GetInt32().Should().Be(0);
        r.GetProperty("updated").GetInt32().Should().Be(1);

        var rows = await _f.DbAsync(db => db.EventPlayers.Where(p => p.FactionPlanId == _planId).ToListAsync());
        rows.Should().ContainSingle();
        rows[0].Name.Should().Be("John Smith Updated");
        rows[0].Callsign.Should().Be("GHOST");
        rows[0].SquadId.Should().Be(squadId, "a re-import must never undo the unit builder (ROST-05)");
        rows[0].Role.Should().Be("Medic");
    }

    [Fact]
    public async Task A_csv_with_errors_is_refused_with_422_and_nothing_is_saved()
    {
        HttpResponseMessage res = await Commit(_owner.Client, "name,email,callsign,team\nGood,good@test.com,A,\n,invalid-email,,");
        res.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await res.JsonAsync()).GetProperty("errorCount").GetInt32().Should().BeGreaterThan(0);
        (await RowCountAsync(_planId)).Should().Be(0);
    }

    [Fact]
    public async Task Import_neither_binds_accounts_nor_sends_email()
    {
        // Someone already confirmed this address with Planning. The import still must not bind it or
        // email anyone: binding happens on confirmation, and M1 decides when players are emailed.
        Person known = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(known.Client, known.Email);
        int mailsBefore = _f.Email.Sent.Count;

        await Commit(_owner.Client, $"name,email,callsign,team\nKnown,{known.Email},K,\nNew Person,new@test.com,N,");

        var rows = await _f.DbAsync(db => db.EventPlayers.Where(p => p.FactionPlanId == _planId).ToListAsync());
        rows.Should().HaveCount(2).And.OnlyContain(p => p.AccountId == null);
        await Task.Delay(200);
        _f.Email.Sent.Count.Should().Be(mailsBefore);
        (await known.Client.GetAsync($"api/plans/{_planId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ── Permissions (the RosterController hole) ──────────────────────────────

    [Fact]
    public async Task A_co_leader_can_import()
    {
        Person atlas = await _f.NewCoLeaderAsync(_planId);
        (await Validate(atlas.Client, OneRow)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Commit(atlas.Client, OneRow)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await RowCountAsync(_planId)).Should().Be(1);
    }

    [Fact]
    public async Task A_co_leader_of_plan_A_cannot_validate_or_import_into_plan_B()
    {
        (Person otherOwner, Guid planB) = await _f.NewPlanAsync("Viper Company");
        Person atlas = await _f.NewCoLeaderAsync(_planId);

        (await Validate(atlas.Client, OneRow, planB)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Commit(atlas.Client, OneRow, planB)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        // Even the owner of plan A, with a plan of their own, gets nothing on plan B.
        (await Commit(_owner.Client, OneRow, planB)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await RowCountAsync(planB)).Should().Be(0);
        otherOwner.Id.Should().NotBe(atlas.Id);
    }

    [Fact]
    public async Task A_player_or_unit_leader_cannot_import()
    {
        (Person player, _) = await _f.NewPlayerAsync(_planId, "Kai Lund");
        (Person knox, _) = await _f.NewPlayerAsync(_planId, "Marcus Lee", "KNOX", Api.Data.Entities.UnitRole.PlatoonLeader);

        foreach (HttpClient c in new[] { player.Client, knox.Client })
        {
            (await Validate(c, OneRow)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await Commit(c, OneRow)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        (await RowCountAsync(_planId)).Should().Be(2);
    }

    [Fact]
    public async Task A_stranger_gets_404()
    {
        Person stranger = await _f.PersonAsync();
        (await Validate(stranger.Client, OneRow)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Commit(stranger.Client, OneRow)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _f.ClientWith(null).PostAsync($"api/plans/{_planId}/roster/commit", Csv(OneRow))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_read_only_api_token_cannot_import()
    {
        HttpClient bot = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, scope: "read"));
        (await Commit(bot, OneRow)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await RowCountAsync(_planId)).Should().Be(0);
    }
}
