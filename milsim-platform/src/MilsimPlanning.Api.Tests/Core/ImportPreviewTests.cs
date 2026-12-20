using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Core;

/// <summary>
/// #1000: the import preview. It must show what would happen and write nothing.
///
/// Somebody pastes a list of OTHER PEOPLE'S names and emails to see what the import would do. They
/// have not decided yet. Nothing from that list should reach the database, and that is the claim
/// these tests exist to hold.
/// </summary>
public class ImportPreviewTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private const string Csv =
        "Name,Email,Callsign,Team\n" +
        "Dana Ruiz,dana.ruiz@example.com,VIPER,Raven\n" +
        "Sam Reed,sam.reed@example.com,KNOX,Raven\n";

    private static MultipartFormDataContent File(string content, string name)
    {
        var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(Encoding.UTF8.GetBytes(content));
        part.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(part, "file", name);
        return form;
    }

    private static async Task<JsonElement> Body(HttpResponseMessage res) =>
        await res.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task A_preview_reads_the_rows_and_writes_nothing()
    {
        // The short name is what the Team column is matched against (#1227): the fixture says Raven.
        (Person owner, Guid planId) = await _f.NewPlanAsync(shortName: "Raven");

        using HttpResponseMessage res =
            await owner.Client.PostAsync($"api/plans/{planId}/import/preview", File(Csv, "roster.csv"));

        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        JsonElement body = await Body(res);
        body.GetProperty("players").GetArrayLength().Should().Be(2);

        /* The claim, asserted rather than assumed: nothing was written. A preview that quietly
         * inserted would pass every assertion above. */
        int players = await _f.DbAsync(async db =>
            await db.EventPlayers.CountAsync(p => p.FactionPlanId == planId));
        players.Should().Be(0, "a preview must write nothing at all");
    }

    [Fact]
    public async Task A_paste_is_previewed_the_same_way_and_also_writes_nothing()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();

        using HttpResponseMessage res = await owner.Client.PostAsJsonAsync(
            $"api/plans/{planId}/import/preview-text",
            new { text = "Dana Ruiz dana.ruiz@example.com\nSam Reed sam.reed@example.com" });

        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());

        int players = await _f.DbAsync(async db =>
            await db.EventPlayers.CountAsync(p => p.FactionPlanId == planId));
        players.Should().Be(0, "a paste preview must write nothing either");
    }

    [Fact]
    public async Task A_file_the_library_cannot_read_is_named_rather_than_parsed()
    {
        /* A PDF roster is the common mistake. The library's answer is a fatal parse message that
         * reads like a fault in the product, so the extension is refused first and the message says
         * what to do instead. */
        (Person owner, Guid planId) = await _f.NewPlanAsync();

        using HttpResponseMessage res =
            await owner.Client.PostAsync($"api/plans/{planId}/import/preview", File("%PDF-1.4", "roster.pdf"));

        ((int)res.StatusCode).Should().Be(400);
        string text = await res.Content.ReadAsStringAsync();
        text.Should().Contain("unreadableFile");
        text.Should().Contain("paste the names", "the refusal must offer the way out, not just say no");
    }

    [Fact]
    public async Task An_empty_paste_is_refused()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync();

        using HttpResponseMessage res = await owner.Client.PostAsJsonAsync(
            $"api/plans/{planId}/import/preview-text", new { text = "   " });

        ((int)res.StatusCode).Should().Be(400);
        (await res.Content.ReadAsStringAsync()).Should().Contain("nothingPasted");
    }

    [Fact]
    public async Task A_player_cannot_preview_an_import()
    {
        /* Import is staff work. A player on the roster can see the plan, and must not be able to
         * read a list of everybody else's email addresses by uploading one. */
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        (Person player, _) = await _f.NewPlayerAsync(planId);
        _ = owner;

        using HttpResponseMessage res =
            await player.Client.PostAsync($"api/plans/{planId}/import/preview", File(Csv, "roster.csv"));

        ((int)res.StatusCode).Should().BeOneOf(403, 404);
    }
}
