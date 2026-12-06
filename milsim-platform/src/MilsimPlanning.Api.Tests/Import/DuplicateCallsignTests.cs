using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Import;

/// <summary>
/// #1000: "Duplicate callsign imported and marked, never dropped; same rule as link join."
///
/// <para>The library's own wording is "Imported. X is Y's; Z is asked to pick another." So both
/// rows land, both keep their callsign, and the leader is told. Dropping one of them silently is
/// the failure this guards.</para>
/// </summary>
public class DuplicateCallsignTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    private async Task<JsonElement> CommitAsync(string paste)
    {
        HttpResponseMessage preview = await _owner.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/import/preview-text", new { text = paste });
        preview.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement body = await preview.Content.ReadFromJsonAsync<JsonElement>();

        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/import/commit", body);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return body;
    }

    private const string TwoWithOneCallsign =
        "Name,Email,Callsign\n" +
        "Dana Ruiz,dana@example.com,Hawk\n" +
        "Sam Reed,sam@example.com,hawk\n";

    [Fact]
    public async Task Both_rows_are_imported_and_both_keep_the_callsign()
    {
        await CommitAsync(TwoWithOneCallsign);

        var rows = await _f.DbAsync(async db => await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == _planId)
            .Select(p => new { p.Email, p.Callsign })
            .ToListAsync());

        rows.Should().HaveCount(2, "neither row may be dropped");
        rows.Should().OnlyContain(r => r.Callsign != null, "neither callsign may be dropped either");
        rows.Select(r => r.Email).Should().BeEquivalentTo(["dana@example.com", "sam@example.com"]);
    }

    [Fact]
    public async Task The_preview_marks_the_duplicate_so_the_leader_sees_it_first()
    {
        JsonElement preview = await CommitAsync(TwoWithOneCallsign);

        JsonElement issues = preview.GetProperty("issues");
        issues.GetArrayLength().Should().BeGreaterThan(0, "a silent duplicate is the failure here");

        string all = issues.GetRawText();
        all.Should().Contain("Imported", "the row lands; the leader is told, not blocked");
        all.Should().Contain("pick another");

        preview.GetProperty("summary").GetProperty("callsignsToFix").GetInt32()
            .Should().Be(1, "the summary counts it, so the leader can see it before committing");
    }

    [Fact]
    public async Task A_callsign_Tracking_cannot_store_is_imported_with_a_suggestion()
    {
        /* Tracking stores Latin-1 only, so a callsign outside it is the real case. "!!!" is
         * perfectly storable and proved nothing when I tried it first. */
        JsonElement preview = await CommitAsync(
            "Name,Email,Callsign\nDana Ruiz,dana@example.com,\u30db\u30fc\u30af\n");

        string all = preview.GetProperty("issues").GetRawText();
        all.Should().Contain("Imported", "never dropped");

        int rows = await _f.DbAsync(async db =>
            await db.EventPlayers.CountAsync(p => p.FactionPlanId == _planId));
        rows.Should().Be(1);
    }

    [Fact]
    public async Task A_link_join_follows_the_same_rule()
    {
        /* "Same rule as link join" in the criterion. Somebody joining with a callsign that is
         * already taken still gets on the side; they are not turned away over a name. */
        await CommitAsync("Name,Email,Callsign\nDana Ruiz,dana@example.com,Hawk\n");

        await _owner.Client.PatchAsJsonAsync($"api/plans/{_planId}/recruiting/settings",
            new { approveOffListJoins = false });
        HttpResponseMessage link = await _owner.Client.PostAsync($"api/plans/{_planId}/recruiting/link", null);
        string slug = (await link.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("slug").GetString()!;

        Person sam = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(sam.Client, sam.Email);
        HttpResponseMessage joined = await sam.Client.PostAsJsonAsync(
            $"api/join/{slug}", new { name = "Sam Reed", callsign = "Hawk" });

        joined.StatusCode.Should().Be(HttpStatusCode.OK, "a taken callsign does not turn somebody away");

        var rows = await _f.DbAsync(async db => await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == _planId).Select(p => p.Callsign).ToListAsync());
        rows.Should().HaveCount(2);
        rows.Should().OnlyContain(c => c == "Hawk");
    }
}
