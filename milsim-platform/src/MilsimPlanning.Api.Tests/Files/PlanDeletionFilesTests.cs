using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MilsimPlanning.Api.Files;
using MilsimPlanning.Api.Maps;
using MilsimPlanning.Api.Tests.Fixtures;
using MilsimPlanning.Api.Tests.Maps;

namespace MilsimPlanning.Api.Tests.Files;

/// <summary>
/// #1252 (M1b review M8): deleting a plan or an account left <c>plans/{planId}/…</c> on disk, and the
/// trace layer's source, page and tiles counted against no quota.
///
/// <para>Each test has a CONTROL: a second plan whose files must survive, or a copy that shares a key.
/// Without them, "the folder is gone" would also pass for code that wipes the whole upload root.</para>
/// </summary>
public class PlanDeletionFilesTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private string PlanDir(Guid planId) => Path.Combine(_f.FilesRoot, "plans", planId.ToString("D"));

    private string PathOf(string key) => Path.Combine(_f.FilesRoot, key.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>A briefing attachment, uploaded and confirmed. Returns its key.</summary>
    private async Task<(Guid SectionId, string Key)> AttachAsync(Person owner, Guid planId)
    {
        HttpResponseMessage made = await owner.Client.PostAsJsonAsync($"api/plans/{planId}/info-sections", new { title = "Situation", bodyMarkdown = "x" });
        made.StatusCode.Should().Be(HttpStatusCode.Created);
        Guid sectionId = (await made.JsonAsync()).GetProperty("id").GetGuid();
        HttpResponseMessage slotRes = await owner.Client.PostAsJsonAsync(
            $"api/plans/{planId}/info-sections/{sectionId}/attachments/upload-url",
            new { fileName = "ao map.png", contentType = "image/png", fileSizeBytes = Png.Length });
        slotRes.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement slot = await slotRes.JsonAsync();
        (await owner.Client.PutAsync(slot.GetProperty("presignedPutUrl").GetString()!, new ByteArrayContent(Png))).StatusCode.Should().Be(HttpStatusCode.OK);
        string key = slot.GetProperty("r2Key").GetString()!;
        (await owner.Client.PostAsJsonAsync($"api/plans/{planId}/info-sections/{sectionId}/attachments/confirm",
            new { r2Key = key, friendlyName = "AO map", contentType = "image/png", fileSizeBytes = Png.Length })).IsSuccessStatusCode.Should().BeTrue();
        File.Exists(PathOf(key)).Should().BeTrue("the upload landed on disk before the delete");
        return (sectionId, key);
    }

    /// <summary>A trace layer taken to "needsPins", so it holds a source file and a page image.</summary>
    private async Task UploadTraceAsync(Person owner, Guid planId)
    {
        HttpResponseMessage up = await TraceLayerTests.UploadAsync(owner.Client, planId, TraceLayerTests.RedBluePng(), "field map.png");
        up.StatusCode.Should().Be(HttpStatusCode.Accepted, await up.Content.ReadAsStringAsync());
        (await TraceLayerTests.WaitForAsync(owner.Client, planId, "needsPins", "failed")).GetProperty("status").GetString().Should().Be("needsPins");
    }

    [Fact]
    public async Task Deleting_a_plan_removes_its_files_and_leaves_other_plans_alone()
    {
        (Person owner, Guid doomed) = await _f.NewPlanAsync(confirmOwner: true);
        (_, string key) = await AttachAsync(owner, doomed);
        await UploadTraceAsync(owner, doomed);
        (Person other, Guid kept) = await _f.NewPlanAsync(confirmOwner: true);
        (_, string keptKey) = await AttachAsync(other, kept);
        Directory.EnumerateFiles(PlanDir(doomed), "*", SearchOption.AllDirectories).Count().Should().BeGreaterThan(2, "attachment, source and page");

        (await owner.Client.DeleteAsync($"api/plans/{doomed}?confirmName=Task%20Force%20Raven")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        Directory.Exists(PlanDir(doomed)).Should().BeFalse("the plan's whole folder goes with its rows");
        File.Exists(PathOf(key)).Should().BeFalse();
        // The controls: another plan's files, and the root itself, stay.
        File.Exists(PathOf(keptKey)).Should().BeTrue();
        Directory.Exists(Path.Combine(_f.FilesRoot, "plans")).Should().BeTrue();
    }

    [Fact]
    public async Task A_copy_keeps_the_file_it_shares_when_the_source_plan_is_deleted()
    {
        // A copy holds the SAME key as its source (no bytes are copied). Wiping plans/{source}/ would
        // break the copy's attachment.
        (Person owner, Guid source) = await _f.NewPlanAsync(confirmOwner: true);
        (Guid sectionId, string key) = await AttachAsync(owner, source);
        HttpResponseMessage copied = await owner.Client.PostAsJsonAsync($"api/plans/{source}/copy", new { copyInfoSectionIds = new[] { sectionId } });
        copied.StatusCode.Should().Be(HttpStatusCode.Created);
        Guid copyId = (await copied.JsonAsync()).GetProperty("id").GetGuid();
        (await _f.DbAsync(db => db.InfoSectionAttachments.CountAsync(a => a.R2Key == key))).Should().Be(2, "the copy shares the key");

        (await owner.Client.DeleteAsync($"api/plans/{source}?confirmName=Task%20Force%20Raven")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        File.Exists(PathOf(key)).Should().BeTrue("the copy still points at it");
        (await _f.DbAsync(db => db.InfoSections.Where(s => s.FactionPlanId == copyId).SelectMany(s => s.Attachments).CountAsync())).Should().Be(1);

        // Once the copy goes too, nothing points at the file, and it goes.
        (await owner.Client.DeleteAsync($"api/plans/{copyId}?confirmName=Task%20Force%20Raven")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        File.Exists(PathOf(key)).Should().BeFalse();
        Directory.Exists(PlanDir(source)).Should().BeFalse();
    }

    [Fact]
    public async Task Deleting_an_account_removes_the_files_of_a_side_that_goes_with_it()
    {
        (Person owner, Guid solo) = await _f.NewPlanAsync(confirmOwner: true);
        await AttachAsync(owner, solo);
        await UploadTraceAsync(owner, solo);
        // The control: a side with a co-leader is handed on, so its files stay.
        HttpResponseMessage second = await owner.Client.PostAsJsonAsync("api/plans", new { eventName = "OP: COLD STEEL", sideName = "Raven" });
        Guid handed = (await second.JsonAsync()).GetProperty("id").GetGuid();
        Person jo = await _f.NewCoLeaderAsync(handed);
        (_, string handedKey) = await AttachAsync(owner, handed);

        (await owner.Client.DeleteAsync("api/account")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        Directory.Exists(PlanDir(solo)).Should().BeFalse();
        (await _f.DbAsync(db => db.FactionPlans.AnyAsync(p => p.Id == handed))).Should().BeTrue();
        File.Exists(PathOf(handedKey)).Should().BeTrue("a side that is handed on keeps its files");
        jo.Id.Should().NotBe(Guid.Empty);
    }

    // ── the trace layer counts against the quota ─────────────────────────────

    [Fact]
    public async Task The_trace_layer_counts_source_page_and_tiles_in_the_quota()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync(confirmOwner: true);
        await UploadTraceAsync(owner, planId);
        var pins = new
        {
            pins = new[]
            {
                new { x = 0.0, y = 0.0, latE7 = 302600000, lonE7 = -977600000 },
                new { x = 1000.0, y = 0.0, latE7 = 302600000, lonE7 = -977400000 },
                new { x = 0.0, y = 1000.0, latE7 = 302400000, lonE7 = -977600000 },
            },
        };
        (await owner.Client.PutAsJsonAsync($"api/plans/{planId}/map/trace/pins", pins)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await TraceLayerTests.WaitForAsync(owner.Client, planId, "ready", "failed")).GetProperty("status").GetString().Should().Be("ready");

        long onDisk = Directory.EnumerateFiles(PlanDir(planId), "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        long counted = await _f.DbAsync(db => db.MapTraceLayers.Where(t => t.FactionPlanId == planId).Select(t => t.StoredBytes).SingleAsync());
        // The old trace folders are deleted when new ones replace them, so what is on disk is the live layer.
        counted.Should().Be(onDisk, "the quota counts every file of the layer, tiles included");
        counted.Should().BeGreaterThan(await _f.DbAsync(db => db.MapTraceLayers.Where(t => t.FactionPlanId == planId).Select(t => t.SizeBytes).SingleAsync()));

        // The plan's space is now exactly full: a briefing file of one byte is refused, which it would
        // not be if only the source file were counted.
        var limits = _f.Services.GetRequiredService<IOptions<UploadQuotaOptions>>().Value;
        limits.MaxBytesPerPlan = counted;
        HttpResponseMessage made = await owner.Client.PostAsJsonAsync($"api/plans/{planId}/info-sections", new { title = "Situation", bodyMarkdown = "x" });
        Guid sectionId = (await made.JsonAsync()).GetProperty("id").GetGuid();
        HttpResponseMessage ask = await owner.Client.PostAsJsonAsync($"api/plans/{planId}/info-sections/{sectionId}/attachments/upload-url",
            new { fileName = "a.png", contentType = "image/png", fileSizeBytes = 1 });
        ask.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);

        // Control: with one byte of room the same request goes through.
        limits.MaxBytesPerPlan = counted + 1;
        (await owner.Client.PostAsJsonAsync($"api/plans/{planId}/info-sections/{sectionId}/attachments/upload-url",
            new { fileName = "a.png", contentType = "image/png", fileSizeBytes = 1 })).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_trace_upload_is_refused_when_the_plan_has_no_room()
    {
        (Person owner, Guid planId) = await _f.NewPlanAsync(confirmOwner: true);
        var limits = _f.Services.GetRequiredService<IOptions<UploadQuotaOptions>>().Value;
        long before = limits.MaxBytesPerPlan;
        limits.MaxBytesPerPlan = 64;
        try
        {
            HttpResponseMessage up = await TraceLayerTests.UploadAsync(owner.Client, planId, TraceLayerTests.RedBluePng(), "field map.png");
            up.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge, await up.Content.ReadAsStringAsync());
            (await _f.DbAsync(db => db.MapTraceLayers.AnyAsync(t => t.FactionPlanId == planId))).Should().BeFalse("nothing was stored");
            Directory.Exists(PlanDir(planId)).Should().BeFalse("no byte was written");

            // Control: with room, the same upload is accepted.
            limits.MaxBytesPerPlan = before;
            (await TraceLayerTests.UploadAsync(owner.Client, planId, TraceLayerTests.RedBluePng(), "field map.png")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        }
        finally { limits.MaxBytesPerPlan = before; }
    }
}
