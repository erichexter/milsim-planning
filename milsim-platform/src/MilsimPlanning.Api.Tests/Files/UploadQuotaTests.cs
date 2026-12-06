using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MilsimPlanning.Api.Files;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Files;

/// <summary>
/// M0 review B2: any self-registered account could fill wolf-prime's root disk.
///
/// The hole was that the upload id was never recorded. <c>NewUpload</c> minted a GUID, handed it to the
/// browser and remembered nothing, so the PUT route accepted ANY GUID a caller invented — and because
/// there was nothing to count, a byte quota could not have been enforced even if one had existed.
/// Anyone could make an account (Tracking's /auth/enter needs no confirmed email), give themselves a
/// plan they own, and PUT 10 MB at a time into endless made-up slots: about 3 GB a minute per account,
/// onto the same filesystem as the OS, /home, the journal and Tracking's own photos.
/// </summary>
public class UploadQuotaTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;
    private Person _owner = null!;
    private Guid _planId;
    private Guid _sectionId;

    public async Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        (_owner, _planId) = await _f.NewPlanAsync(confirmOwner: true);
        _sectionId = await NewSectionAsync();
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private async Task<Guid> NewSectionAsync()
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/info-sections", new { title = "Situation", bodyMarkdown = "x" });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await res.JsonAsync()).GetProperty("id").GetGuid();
    }

    private async Task<JsonElement> SlotAsync(long declared = 12, HttpClient? client = null, Guid? section = null)
    {
        HttpResponseMessage res = await (client ?? _owner.Client).PostAsJsonAsync(
            $"api/plans/{_planId}/info-sections/{section ?? _sectionId}/attachments/upload-url",
            new { fileName = "ao map.png", contentType = "image/png", fileSizeBytes = declared });
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return await res.JsonAsync();
    }

    // ── the hole itself ──────────────────────────────────────────────────────

    [Fact]
    public async Task An_invented_upload_id_is_refused()
    {
        // The whole of B2 in one assertion: a GUID the server never issued buys no disk space.
        string url = $"/plan/api/plans/{_planId}/files/{_sectionId}/{Guid.NewGuid():D}/ao_map.png";

        HttpResponseMessage res = await _owner.Client.PutAsync(url, new ByteArrayContent(Png));

        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await res.Content.ReadAsStringAsync()).Should().Contain("noSuchUploadSlot");
    }

    [Fact]
    public async Task An_issued_slot_works_once_and_then_is_spent()
    {
        JsonElement slot = await SlotAsync();
        string url = slot.GetProperty("presignedPutUrl").GetString()!;

        (await _owner.Client.PutAsync(url, new ByteArrayContent(Png))).StatusCode.Should().Be(HttpStatusCode.OK);

        HttpResponseMessage again = await _owner.Client.PutAsync(url, new ByteArrayContent(Png));
        again.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await again.Content.ReadAsStringAsync()).Should().Contain("uploadSlotUsed");
    }

    [Fact]
    public async Task A_slot_cannot_be_used_for_a_different_resource()
    {
        Guid other = await NewSectionAsync();
        JsonElement slot = await SlotAsync();
        Guid uploadId = slot.GetProperty("uploadId").GetGuid();

        // Same plan, same issued id, pointed at another section of that plan.
        HttpResponseMessage res = await _owner.Client.PutAsync(
            $"/plan/api/plans/{_planId}/files/{other}/{uploadId:D}/ao_map.png", new ByteArrayContent(Png));

        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_slot_cannot_be_used_for_a_different_file_name()
    {
        JsonElement slot = await SlotAsync();
        Guid uploadId = slot.GetProperty("uploadId").GetGuid();

        HttpResponseMessage res = await _owner.Client.PutAsync(
            $"/plan/api/plans/{_planId}/files/{_sectionId}/{uploadId:D}/something_else.png",
            new ByteArrayContent(Png));

        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_stale_slot_is_refused()
    {
        JsonElement slot = await SlotAsync();
        string url = slot.GetProperty("presignedPutUrl").GetString()!;

        _f.Clock.Advance(TimeSpan.FromMinutes(61));

        HttpResponseMessage res = await _owner.Client.PutAsync(url, new ByteArrayContent(Png));

        res.StatusCode.Should().Be(HttpStatusCode.Gone);
        (await res.Content.ReadAsStringAsync()).Should().Contain("uploadSlotExpired");
    }

    // ── quotas ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_plan_cannot_hold_more_than_its_quota()
    {
        await using var f = new PlanningApiFactory(pg.ConnectionString,
            new Dictionary<string, string?> { ["Uploads:MaxBytesPerPlan"] = "4096" });
        (Person owner, Guid planId) = await f.NewPlanAsync(confirmOwner: true);
        Guid section = (await (await owner.Client.PostAsJsonAsync(
            $"api/plans/{planId}/info-sections", new { title = "S", bodyMarkdown = "x" })).JsonAsync())
            .GetProperty("id").GetGuid();

        // Asking for more than the plan may hold is refused before a byte is written.
        HttpResponseMessage res = await owner.Client.PostAsJsonAsync(
            $"api/plans/{planId}/info-sections/{section}/attachments/upload-url",
            new { fileName = "big.png", contentType = "image/png", fileSizeBytes = 8192 });

        res.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        (await res.Content.ReadAsStringAsync()).Should().Contain("planStorageFull");
    }

    [Fact]
    public async Task Pending_slots_count_against_the_quota()
    {
        // Otherwise a caller asks for a thousand slots while each one looks individually fine, and the
        // quota only notices as the last one lands.
        await using var f = new PlanningApiFactory(pg.ConnectionString,
            new Dictionary<string, string?> { ["Uploads:MaxBytesPerPlan"] = "4096" });
        (Person owner, Guid planId) = await f.NewPlanAsync(confirmOwner: true);
        Guid section = (await (await owner.Client.PostAsJsonAsync(
            $"api/plans/{planId}/info-sections", new { title = "S", bodyMarkdown = "x" })).JsonAsync())
            .GetProperty("id").GetGuid();

        async Task<HttpStatusCode> Ask(long bytes) =>
            (await owner.Client.PostAsJsonAsync(
                $"api/plans/{planId}/info-sections/{section}/attachments/upload-url",
                new { fileName = "f.png", contentType = "image/png", fileSizeBytes = bytes })).StatusCode;

        (await Ask(2048)).Should().Be(HttpStatusCode.OK);
        (await Ask(2048)).Should().Be(HttpStatusCode.OK, "exactly fills the quota");
        (await Ask(1)).Should().Be(HttpStatusCode.RequestEntityTooLarge, "nothing left, though nothing was uploaded");
    }

    [Fact]
    public async Task Understating_the_size_does_not_get_past_the_quota()
    {
        // The binding check is the real byte count, not Content-Length and not the declared size.
        await using var f = new PlanningApiFactory(pg.ConnectionString,
            new Dictionary<string, string?> { ["Uploads:MaxBytesPerPlan"] = "64" });
        (Person owner, Guid planId) = await f.NewPlanAsync(confirmOwner: true);
        Guid section = (await (await owner.Client.PostAsJsonAsync(
            $"api/plans/{planId}/info-sections", new { title = "S", bodyMarkdown = "x" })).JsonAsync())
            .GetProperty("id").GetGuid();

        JsonElement slot = await (await owner.Client.PostAsJsonAsync(
            $"api/plans/{planId}/info-sections/{section}/attachments/upload-url",
            new { fileName = "f.png", contentType = "image/png", fileSizeBytes = 1 })).JsonAsync();

        // Declares 1 byte, sends 200.
        HttpResponseMessage res = await owner.Client.PutAsync(
            slot.GetProperty("presignedPutUrl").GetString()!, new ByteArrayContent(new byte[200]));

        res.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);

        // And the bytes are not left behind on the disk.
        string key = slot.GetProperty("r2Key").GetString()!;
        File.Exists(Path.Combine(f.FilesRoot, key.Replace('/', Path.DirectorySeparatorChar)))
            .Should().BeFalse("a refused upload leaves nothing behind");
    }

    [Fact]
    public async Task An_account_quota_spans_its_plans()
    {
        // The plan quota alone would let one account with fifty plans hold fifty times as much.
        await using var f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?>
        {
            ["Uploads:MaxBytesPerPlan"] = "1048576",
            ["Uploads:MaxBytesPerAccount"] = "4096",
        });
        (Person owner, Guid planA) = await f.NewPlanAsync(confirmOwner: true);

        async Task<HttpStatusCode> AskOn(Guid plan)
        {
            Guid section = (await (await owner.Client.PostAsJsonAsync(
                $"api/plans/{plan}/info-sections", new { title = "S", bodyMarkdown = "x" })).JsonAsync())
                .GetProperty("id").GetGuid();
            return (await owner.Client.PostAsJsonAsync(
                $"api/plans/{plan}/info-sections/{section}/attachments/upload-url",
                new { fileName = "f.png", contentType = "image/png", fileSizeBytes = 3072 })).StatusCode;
        }

        (await AskOn(planA)).Should().Be(HttpStatusCode.OK);

        HttpResponseMessage second = await owner.Client.PostAsJsonAsync("api/plans",
            new { eventName = "Second game", sideName = "BLUFOR", timeZone = "America/Chicago" });
        second.StatusCode.Should().Be(HttpStatusCode.Created);
        Guid planB = (await second.JsonAsync()).GetProperty("id").GetGuid();

        (await AskOn(planB)).Should().Be(HttpStatusCode.RequestEntityTooLarge,
            "a second plan does not reset the account's own quota");
    }

    // ── the sweeper ──────────────────────────────────────────────────────────

    [Fact]
    public async Task An_abandoned_slot_is_swept_and_gives_its_space_back()
    {
        // Pending slots count, so without a sweep a leader who abandoned an upload would find their plan
        // permanently short of space with no file to delete to get it back.
        JsonElement slot = await SlotAsync(declared: 5000);
        Guid uploadId = slot.GetProperty("uploadId").GetGuid();

        (await _f.DbAsync(db => db.UploadSlots.CountAsync(u => u.Id == uploadId))).Should().Be(1);

        _f.Clock.Advance(TimeSpan.FromHours(25));

        var sweeper = _f.Services.GetRequiredService<IEnumerable<IHostedService>>()
            .OfType<OrphanUploadSweeper>().Single();
        var limits = _f.Services.GetRequiredService<IOptions<UploadQuotaOptions>>().Value;
        await sweeper.SweepOnceAsync(limits, CancellationToken.None);

        (await _f.DbAsync(db => db.UploadSlots.CountAsync(u => u.Id == uploadId))).Should().Be(0);
    }

    [Fact]
    public async Task A_confirmed_file_is_never_swept()
    {
        // The counter-check. A sweeper that took confirmed files would quietly delete briefing documents.
        JsonElement slot = await SlotAsync();
        (await _owner.Client.PutAsync(slot.GetProperty("presignedPutUrl").GetString()!, new ByteArrayContent(Png)))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        Guid uploadId = slot.GetProperty("uploadId").GetGuid();

        _f.Clock.Advance(TimeSpan.FromDays(30));

        var sweeper = _f.Services.GetRequiredService<IEnumerable<IHostedService>>()
            .OfType<OrphanUploadSweeper>().Single();
        var limits = _f.Services.GetRequiredService<IOptions<UploadQuotaOptions>>().Value;
        await sweeper.SweepOnceAsync(limits, CancellationToken.None);

        (await _f.DbAsync(db => db.UploadSlots.CountAsync(u => u.Id == uploadId))).Should().Be(1);
        File.Exists(Path.Combine(_f.FilesRoot,
            slot.GetProperty("r2Key").GetString()!.Replace('/', Path.DirectorySeparatorChar)))
            .Should().BeTrue("the bytes of a used slot stay");
    }
}
