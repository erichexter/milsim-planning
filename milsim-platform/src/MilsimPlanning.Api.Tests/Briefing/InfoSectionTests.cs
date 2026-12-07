using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Briefing;

/// <summary>The briefing (CONT-01..05): staff write, the side reads, attachments live on Planning's disk.</summary>
public class InfoSectionTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    private string P(string path, Guid? planId = null) => $"api/plans/{planId ?? _planId}/info-sections{path}";

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private async Task<Guid> CreateSectionAsync(HttpClient c, string title = "Situation", Guid? planId = null)
    {
        HttpResponseMessage res = await c.PostAsJsonAsync(P("", planId), new { title, bodyMarkdown = "## Enemy\nOPFOR holds the ridge." });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await res.JsonAsync()).GetProperty("id").GetGuid();
    }

    /// <summary>The whole upload: ask for a slot, PUT the bytes with the bearer token, confirm.</summary>
    private async Task<Guid> AttachAsync(HttpClient c, Guid sectionId, Guid? planId = null)
    {
        JsonElement slot = await (await c.PostAsJsonAsync(P($"/{sectionId}/attachments/upload-url", planId),
            new { fileName = "ao map.png", contentType = "image/png", fileSizeBytes = Png.Length })).JsonAsync();
        string putUrl = slot.GetProperty("presignedPutUrl").GetString()!;
        putUrl.Should().StartWith($"/plan/api/plans/{planId ?? _planId}/files/{sectionId}/");
        (await c.PutAsync(putUrl, new ByteArrayContent(Png))).StatusCode.Should().Be(HttpStatusCode.OK);

        HttpResponseMessage res = await c.PostAsJsonAsync(P($"/{sectionId}/attachments/confirm", planId),
            new { r2Key = slot.GetProperty("r2Key").GetString(), friendlyName = "AO map", contentType = "image/png", fileSizeBytes = 999 });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        JsonElement a = await res.JsonAsync();
        a.GetProperty("fileSizeBytes").GetInt64().Should().Be(Png.Length, "the size comes from the stored file, not the client");
        return a.GetProperty("id").GetGuid();
    }

    /// <summary>Players read only PUBLISHED sections (B01), so a test about what a player sees publishes first.</summary>
    private async Task PublishAsync(HttpClient c, Guid sectionId, Guid? planId = null) =>
        (await c.PostAsync(P($"/{sectionId}/publish", planId), null)).StatusCode.Should().Be(HttpStatusCode.OK);

    [Fact]
    public async Task Staff_write_sections_and_the_side_reads_them_in_order()
    {
        Person atlas = await _f.NewCoLeaderAsync(_planId);
        Guid a = await CreateSectionAsync(_owner.Client, "Situation");
        Guid b = await CreateSectionAsync(atlas.Client, "Mission");
        (await atlas.Client.PutAsJsonAsync(P($"/{a}"), new { title = "Situation (updated)", bodyMarkdown = "new" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _owner.Client.PatchAsJsonAsync(P("/reorder"), new { orderedIds = new[] { b, a } })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // ATLAS edited Situation, so ATLAS holds its lock and ATLAS publishes it; the owner publishes Mission.
        await PublishAsync(atlas.Client, a);
        await PublishAsync(_owner.Client, b);

        (Person player, _) = await _f.NewPlayerAsync(_planId);
        JsonElement list = await player.Client.GetFromJsonAsync<JsonElement>(P(""));
        list.EnumerateArray().Select(s => s.GetProperty("title").GetString()).Should().Equal("Mission", "Situation (updated)");

        (await _owner.Client.DeleteAsync(P($"/{b}"))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await player.Client.GetFromJsonAsync<JsonElement>(P(""))).GetArrayLength().Should().Be(1);

        var log = await _f.DbAsync(db => db.PlanActivities.Where(x => x.FactionPlanId == _planId).Select(x => x.Action).ToListAsync());
        log.Should().Contain(["briefing.sectionCreated", "briefing.sectionUpdated", "briefing.reordered", "briefing.sectionDeleted"]);
    }

    [Fact]
    public async Task A_section_needs_a_title()
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(P(""), new { title = "", bodyMarkdown = "x" });
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.ReasonAsync()).Should().Be("titleBlank");
    }

    [Fact]
    public async Task Players_read_but_cannot_write_and_strangers_get_404()
    {
        Guid section = await CreateSectionAsync(_owner.Client);
        (Person player, _) = await _f.NewPlayerAsync(_planId);
        (await player.Client.PostAsJsonAsync(P(""), new { title = "x" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await player.Client.PutAsJsonAsync(P($"/{section}"), new { title = "x" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await player.Client.DeleteAsync(P($"/{section}"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await player.Client.PostAsJsonAsync(P($"/{section}/attachments/upload-url"), new { fileName = "a.png", contentType = "image/png", fileSizeBytes = 10 }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        Person stranger = await _f.PersonAsync();
        (await stranger.Client.GetAsync(P(""))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.Client.PostAsJsonAsync(P(""), new { title = "x" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task An_attachment_is_uploaded_confirmed_and_read_back_by_a_player()
    {
        Guid section = await CreateSectionAsync(_owner.Client);
        Guid attachment = await AttachAsync(_owner.Client, section);
        await PublishAsync(_owner.Client, section);

        (Person player, _) = await _f.NewPlayerAsync(_planId);
        JsonElement list = await player.Client.GetFromJsonAsync<JsonElement>(P(""));
        JsonElement a = list[0].GetProperty("attachments")[0];
        a.GetProperty("friendlyName").GetString().Should().Be("AO map");
        a.TryGetProperty("r2Key", out _).Should().BeFalse("storage keys stay on the server");

        string url = (await player.Client.GetFromJsonAsync<JsonElement>(P($"/{section}/attachments/{attachment}/download-url"))).GetProperty("downloadUrl").GetString()!;
        HttpResponseMessage file = await player.Client.GetAsync(url);
        file.StatusCode.Should().Be(HttpStatusCode.OK);
        file.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        (await file.Content.ReadAsByteArrayAsync()).Should().Equal(Png);

        (await _f.ClientWith(null).GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Person stranger = await _f.PersonAsync();
        (await stranger.Client.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("map.png", "image/png", 26L * 1024 * 1024, "fileTooLarge")]   // over the 25 MB file limit (B01, #1023)
    [InlineData("page.html", "text/html", 100L, "fileTypeNotAllowed")]
    [InlineData("logo.svg", "image/svg+xml", 100L, "fileTypeNotAllowed")]
    public async Task Upload_slots_check_size_and_type(string fileName, string contentType, long size, string reason)
    {
        Guid section = await CreateSectionAsync(_owner.Client);
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(P($"/{section}/attachments/upload-url"), new { fileName, contentType, fileSizeBytes = size });
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.ReasonAsync()).Should().Be(reason);
    }

    [Fact]
    public async Task The_upload_target_needs_staff_of_that_plan_and_a_section_of_that_plan()
    {
        Guid section = await CreateSectionAsync(_owner.Client);
            // The REAL size. A write is now bounded by what its slot reserved, so declaring 10 and
            // sending 12 is refused — correctly. These tests are about who may write and which key
            // confirms, not about sizes.
        JsonElement slot = await (await _owner.Client.PostAsJsonAsync(P($"/{section}/attachments/upload-url"),
            new { fileName = "a.png", contentType = "image/png", fileSizeBytes = Png.Length })).JsonAsync();
        string putUrl = slot.GetProperty("presignedPutUrl").GetString()!;

        (await _f.ClientWith(null).PutAsync(putUrl, new ByteArrayContent(Png))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (Person player, _) = await _f.NewPlayerAsync(_planId);
        (await player.Client.PutAsync(putUrl, new ByteArrayContent(Png))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        Person stranger = await _f.PersonAsync();
        (await stranger.Client.PutAsync(putUrl, new ByteArrayContent(Png))).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Staff of another plan cannot write into this plan's folder through their own plan id either.
        (Person otherOwner, Guid planB) = await _f.NewPlanAsync("Viper Company", confirmOwner: true);
        (await otherOwner.Client.PutAsync($"/plan/api/plans/{planB}/files/{section}/{Guid.NewGuid()}/a.png", new ByteArrayContent(Png)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        // A slot is written once: a confirmed file cannot be swapped.
        (await _owner.Client.PutAsync(putUrl, new ByteArrayContent(Png))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _owner.Client.PutAsync(putUrl, new ByteArrayContent([1, 2, 3]))).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Theory]
    [InlineData("..")]
    [InlineData(".hidden")]
    [InlineData("%2E%2E")]
    [InlineData("a%2Fb.png")]
    [InlineData("..%5C..%5Cx.png")]
    public async Task The_upload_target_refuses_file_names_that_could_leave_the_folder(string fileName)
    {
        Guid section = await CreateSectionAsync(_owner.Client);
        HttpResponseMessage res = await _owner.Client.PutAsync($"/plan/api/plans/{_planId}/files/{section}/{Guid.NewGuid()}/{fileName}", new ByteArrayContent(Png));
        ((int)res.StatusCode).Should().BeOneOf(400, 404, 405);
        (Directory.Exists(_f.FilesRoot) ? Directory.EnumerateFiles(_f.FilesRoot, "*", SearchOption.AllDirectories) : []).Should().BeEmpty();
    }

    [Fact]
    public async Task Confirm_takes_only_a_key_made_for_this_section_of_this_plan()
    {
        Guid section = await CreateSectionAsync(_owner.Client);
        Guid other = await CreateSectionAsync(_owner.Client, "Other");
        JsonElement slot = await (await _owner.Client.PostAsJsonAsync(P($"/{other}/attachments/upload-url"),
            new { fileName = "a.png", contentType = "image/png", fileSizeBytes = Png.Length })).JsonAsync();
        await _owner.Client.PutAsync(slot.GetProperty("presignedPutUrl").GetString()!, new ByteArrayContent(Png));
        string key = slot.GetProperty("r2Key").GetString()!;

        async Task<string?> Confirm(Guid sectionId, string k) =>
            await (await _owner.Client.PostAsJsonAsync(P($"/{sectionId}/attachments/confirm"),
                new { r2Key = k, friendlyName = "x", contentType = "image/png", fileSizeBytes = 1 })).ReasonAsync();

        (await Confirm(section, key)).Should().Be("badFileKey");
        (await Confirm(section, "../../etc/passwd")).Should().Be("badFileKey");
        (await Confirm(section, $"plans/{Guid.NewGuid()}/{section}/{Guid.NewGuid()}/a.png")).Should().Be("badFileKey");
        (await Confirm(other, key.Replace("a.png", "missing.png"))).Should().Be("notUploaded");
    }

    [Fact]
    public async Task No_route_reaches_a_section_or_attachment_of_another_plan()
    {
        // BARON leads both plans; the route's plan decides.
        HttpResponseMessage created = await _owner.Client.PostAsJsonAsync("api/plans", new { eventName = "OP: COLD STEEL", sideName = "Raven" });
        Guid planB = (await created.JsonAsync()).GetProperty("id").GetGuid();
        Guid sectionB = await CreateSectionAsync(_owner.Client, "B", planB);
        Guid sectionB2 = await CreateSectionAsync(_owner.Client, "B2", planB);
        Guid attachmentB = await AttachAsync(_owner.Client, sectionB, planB);
        await CreateSectionAsync(_owner.Client, "A");

        async Task NotFound(Task<HttpResponseMessage> call) => (await call).StatusCode.Should().Be(HttpStatusCode.NotFound);
        await NotFound(_owner.Client.PutAsJsonAsync(P($"/{sectionB}"), new { title = "hijacked" }));
        await NotFound(_owner.Client.DeleteAsync(P($"/{sectionB}")));
        await NotFound(_owner.Client.PostAsJsonAsync(P($"/{sectionB}/attachments/upload-url"), new { fileName = "a.png", contentType = "image/png", fileSizeBytes = 1 }));
        await NotFound(_owner.Client.GetAsync(P($"/{sectionB}/attachments/{attachmentB}/download-url")));
        await NotFound(_owner.Client.GetAsync(P($"/{sectionB}/attachments/{attachmentB}/file")));
        await NotFound(_owner.Client.PutAsync($"/plan/api/plans/{_planId}/files/{sectionB}/{Guid.NewGuid()}/a.png", new ByteArrayContent(Png)));
        await _owner.Client.PatchAsJsonAsync(P("/reorder"), new { orderedIds = new[] { sectionB2, sectionB } });

        var b = await _f.DbAsync(db => db.InfoSections.Where(s => s.FactionPlanId == planB).OrderBy(s => s.Order).ToListAsync());
        b.Select(s => s.Title).Should().Equal("B", "B2");
    }
}
