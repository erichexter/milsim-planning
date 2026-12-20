using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Maps;

/// <summary>Map links and files: staff add and remove, the side reads, resources stay inside their plan.</summary>
public class MapResourceTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    private string P(string path, Guid? planId = null) => $"api/plans/{planId ?? _planId}/map-resources{path}";

    private static readonly byte[] Kmz = [0x50, 0x4B, 3, 4, 9, 9, 9];

    private async Task<Guid> AddLinkAsync(HttpClient c, Guid? planId = null)
    {
        HttpResponseMessage res = await c.PostAsJsonAsync(P("/external", planId),
            new { externalUrl = "https://caltopo.com/m/ABC1", instructions = "Open in CalTopo", friendlyName = "AO map" });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await res.JsonAsync()).GetProperty("id").GetGuid();
    }

    private async Task<Guid> UploadAsync(HttpClient c, Guid? planId = null)
    {
        Guid id = Guid.NewGuid();
        JsonElement slot = await (await c.PostAsJsonAsync(P($"/{id}/upload-url", planId),
            new { fileName = "field.kmz", contentType = "application/vnd.google-earth.kmz", fileSizeBytes = Kmz.Length, friendlyName = "Field KMZ" })).JsonAsync();
        (await c.PutAsync(slot.GetProperty("presignedPutUrl").GetString()!, new ByteArrayContent(Kmz))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await c.PostAsJsonAsync(P($"/{id}/confirm", planId),
            new { r2Key = slot.GetProperty("r2Key").GetString(), contentType = "application/vnd.google-earth.kmz", fileSizeBytes = Kmz.Length }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        return id;
    }

    [Fact]
    public async Task Staff_add_links_and_files_and_players_read_them()
    {
        Person atlas = await _f.NewCoLeaderAsync(_planId);
        await AddLinkAsync(atlas.Client);
        Guid file = await UploadAsync(_owner.Client);

        (Person player, _) = await _f.NewPlayerAsync(_planId);
        JsonElement list = await player.Client.GetFromJsonAsync<JsonElement>(P(""));
        list.EnumerateArray().Select(r => r.GetProperty("isFile").GetBoolean()).Should().Equal(false, true);
        list[0].GetProperty("externalUrl").GetString().Should().Be("https://caltopo.com/m/ABC1");
        // MP1 shows each file's size; a link has none (#1027).
        list.EnumerateArray().Select(r => r.GetProperty("sizeBytes").ValueKind == JsonValueKind.Null ? -1 : r.GetProperty("sizeBytes").GetInt64())
            .Should().Equal(-1, Kmz.Length);

        string url = (await player.Client.GetFromJsonAsync<JsonElement>(P($"/{file}/download-url"))).GetProperty("downloadUrl").GetString()!;
        HttpResponseMessage res = await player.Client.GetAsync(url);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        (await res.Content.ReadAsByteArrayAsync()).Should().Equal(Kmz);
        res.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");

        var log = await _f.DbAsync(db => db.PlanActivities.Where(a => a.FactionPlanId == _planId).Select(a => a.Action).ToListAsync());
        log.Should().Contain(["map.linkAdded", "map.fileAdded"]);
    }

    /// <summary>
    /// M7 (#1248): a leaders-only file or link never reaches a plain player, by list, link or bytes. The
    /// squad leader is the control: the same calls work for them, so a 404 here is the audience rule and
    /// not a broken route. The plain player still gets the side's own link, so the list is not just empty.
    /// </summary>
    [Fact]
    public async Task A_plain_player_never_sees_a_leaders_only_file_or_link()
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(P("/external"),
            new { externalUrl = "https://caltopo.com/m/STAFF", friendlyName = "Staff map", leadersOnly = true });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        (await res.JsonAsync()).GetProperty("leadersOnly").GetBoolean().Should().BeTrue();
        await AddLinkAsync(_owner.Client);
        Guid file = await UploadAsync(_owner.Client);
        (await _owner.Client.PutAsJsonAsync(P($"/{file}/audience"), new { leadersOnly = true })).StatusCode.Should().Be(HttpStatusCode.OK);

        (Person player, _) = await _f.NewPlayerAsync(_planId);
        (Person squadLeader, _) = await _f.NewPlayerAsync(_planId, "Sam", unit: UnitRole.SquadLeader);

        JsonElement mine = await player.Client.GetFromJsonAsync<JsonElement>(P(""));
        mine.EnumerateArray().Select(r => r.GetProperty("friendlyName").GetString()).Should().Equal("AO map");
        mine.GetRawText().Should().NotContain("STAFF");
        (await player.Client.GetAsync(P($"/{file}/download-url"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await player.Client.GetAsync(P($"/{file}/file"))).StatusCode.Should().Be(HttpStatusCode.NotFound);

        JsonElement theirs = await squadLeader.Client.GetFromJsonAsync<JsonElement>(P(""));
        theirs.EnumerateArray().Select(r => r.GetProperty("friendlyName").GetString()).Should().Equal("Staff map", "AO map", "Field KMZ");
        (await squadLeader.Client.GetAsync(P($"/{file}/download-url"))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await squadLeader.Client.GetAsync(P($"/{file}/file"))).StatusCode.Should().Be(HttpStatusCode.OK);

        // Back to the whole side: the player gets it again.
        (await _owner.Client.PutAsJsonAsync(P($"/{file}/audience"), new { leadersOnly = false })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await player.Client.GetAsync(P($"/{file}/file"))).StatusCode.Should().Be(HttpStatusCode.OK);
        var log = await _f.DbAsync(db => db.PlanActivities.Where(a => a.FactionPlanId == _planId).Select(a => a.Action).ToListAsync());
        log.Should().Contain(["map.leadersOnly", "map.everyone"]);
    }

    /// <summary>
    /// The web client sends no audience when a file is replaced. That must not open a leaders-only file
    /// to the side: only the audience route widens it.
    /// </summary>
    [Fact]
    public async Task Replacing_a_leaders_only_file_keeps_it_leaders_only()
    {
        Guid file = await UploadAsync(_owner.Client);
        (await _owner.Client.PutAsJsonAsync(P($"/{file}/audience"), new { leadersOnly = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _owner.Client.PostAsJsonAsync(P($"/{file}/upload-url"),
            new { fileName = "v2.pdf", contentType = "application/pdf", fileSizeBytes = 10, friendlyName = "Field v2" })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _f.DbAsync(db => db.MapResources.SingleAsync(r => r.Id == file))).LeadersOnly.Should().BeTrue();
    }

    [Theory]
    [InlineData("javascript:alert(document.cookie)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("not a url")]
    public async Task A_map_link_must_be_a_web_address(string url)
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(P("/external"), new { externalUrl = url, friendlyName = "x" });
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.ReasonAsync()).Should().Be("badUrl");
    }

    [Fact]
    public async Task Upload_slots_refuse_types_that_could_run_script()
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(P($"/{Guid.NewGuid()}/upload-url"),
            new { fileName = "map.svg", contentType = "image/svg+xml", fileSizeBytes = 100, friendlyName = "Map" });
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.ReasonAsync()).Should().Be("fileTypeNotAllowed");
        (await _f.DbAsync(db => db.MapResources.CountAsync(r => r.FactionPlanId == _planId))).Should().Be(0);
    }

    [Fact]
    public async Task Confirm_must_name_the_pending_key()
    {
        Guid id = Guid.NewGuid();
        JsonElement slot = await (await _owner.Client.PostAsJsonAsync(P($"/{id}/upload-url"),
            new { fileName = "a.pdf", contentType = "application/pdf", fileSizeBytes = 10, friendlyName = "Map" })).JsonAsync();
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(P($"/{id}/confirm"), new { r2Key = "plans/x/y", contentType = "application/pdf", fileSizeBytes = 10 });
        (await res.ReasonAsync()).Should().Be("badFileKey");
        res = await _owner.Client.PostAsJsonAsync(P($"/{id}/confirm"), new { r2Key = slot.GetProperty("r2Key").GetString(), contentType = "application/pdf", fileSizeBytes = 10 });
        (await res.ReasonAsync()).Should().Be("notUploaded");
    }

    [Fact]
    public async Task Staff_delete_and_players_cannot()
    {
        Guid link = await AddLinkAsync(_owner.Client);
        (Person player, _) = await _f.NewPlayerAsync(_planId);
        (await player.Client.DeleteAsync(P($"/{link}"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await player.Client.PostAsJsonAsync(P("/external"), new { externalUrl = "https://x.test", friendlyName = "x" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await player.Client.PutAsJsonAsync(P($"/{link}/audience"), new { leadersOnly = false })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await player.Client.PostAsJsonAsync(P($"/{Guid.NewGuid()}/upload-url"), new { fileName = "a.pdf", contentType = "application/pdf", fileSizeBytes = 1 }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await _owner.Client.DeleteAsync(P($"/{link}"))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await player.Client.GetFromJsonAsync<JsonElement>(P(""))).GetArrayLength().Should().Be(0);

        Person stranger = await _f.PersonAsync();
        (await stranger.Client.GetAsync(P(""))).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task No_route_reaches_a_map_of_another_plan()
    {
        (Person otherOwner, Guid planB) = await _f.NewPlanAsync("Viper Company", confirmOwner: true);
        Guid linkB = await AddLinkAsync(otherOwner.Client, planB);
        Guid fileB = await UploadAsync(otherOwner.Client, planB);
        Person atlas = await _f.NewCoLeaderAsync(_planId);

        async Task NotFound(Task<HttpResponseMessage> call) => (await call).StatusCode.Should().Be(HttpStatusCode.NotFound);
        await NotFound(atlas.Client.DeleteAsync(P($"/{linkB}")));
        await NotFound(atlas.Client.PutAsJsonAsync(P($"/{linkB}/audience"), new { leadersOnly = true }));
        await NotFound(atlas.Client.GetAsync(P($"/{fileB}/download-url")));
        await NotFound(atlas.Client.GetAsync(P($"/{fileB}/file")));
        await NotFound(atlas.Client.PostAsJsonAsync(P($"/{fileB}/confirm"), new { r2Key = "x", contentType = "application/pdf", fileSizeBytes = 1 }));
        // Naming plan B's resource id for an upload in plan A neither hijacks it nor fails on the key.
        await NotFound(atlas.Client.PostAsJsonAsync(P($"/{fileB}/upload-url"),
            new { fileName = "a.pdf", contentType = "application/pdf", fileSizeBytes = 10, friendlyName = "mine now" }));

        var b = await _f.DbAsync(db => db.MapResources.Where(r => r.FactionPlanId == planB).ToListAsync());
        b.Should().HaveCount(2);
        b.Single(r => r.Id == fileB).FriendlyName.Should().Be("Field KMZ");
    }
}
