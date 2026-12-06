using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Files;

/// <summary>
/// The M0 gate re-review's narrowed B2: the per-plan and per-account quotas bound what ONE plan or ONE
/// account holds, and neither bounds what everybody holds between them. Plus the three ways the first
/// version could be walked around: declaring no size at all, two requests racing the same check, and a
/// throwaway account with no confirmed address.
/// </summary>
public class QuotaHardeningTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private static async Task<string?> Reason(HttpResponseMessage res) =>
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString();

    private async Task<(Person Owner, Guid PlanId, Guid SectionId)> PlanWithSectionAsync(PlanningApiFactory f)
    {
        (Person owner, Guid planId) = await f.NewPlanAsync(confirmOwner: true);
        HttpResponseMessage res = await owner.Client.PostAsJsonAsync(
            $"api/plans/{planId}/info-sections", new { title = "Situation", bodyMarkdown = "x" });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return (owner, planId, (await res.JsonAsync()).GetProperty("id").GetGuid());
    }

    private static Task<HttpResponseMessage> AskAsync(Person owner, Guid planId, Guid sectionId, object body) =>
        owner.Client.PostAsJsonAsync($"api/plans/{planId}/info-sections/{sectionId}/attachments/upload-url", body);

    /// <summary>
    /// A PUT with no Content-Length, so the server cannot refuse it on the client's own word about the
    /// size and the write itself has to be what bounds it.
    /// </summary>
    private static Task<HttpResponseMessage> ChunkedPutAsync(Person owner, string url, int bytes)
    {
        var content = new StreamContent(new MemoryStream(new byte[bytes]));
        var request = new HttpRequestMessage(HttpMethod.Put, url) { Content = content };
        request.Headers.TransferEncodingChunked = true;
        return owner.Client.SendAsync(request);
    }

    // ── a confirmed address before any disk ───────────────────────────────────

    [Fact]
    public async Task An_unconfirmed_account_gets_no_upload_link()
    {
        // Anyone can make an account and give themselves a plan they own, so without this the only thing
        // between a throwaway account and the disk was the quota.
        (Person owner, Guid planId) = await _f.NewPlanAsync();     // deliberately NOT confirmed
        Guid sectionId = (await (await owner.Client.PostAsJsonAsync(
            $"api/plans/{planId}/info-sections", new { title = "S", bodyMarkdown = "x" })).JsonAsync())
            .GetProperty("id").GetGuid();

        HttpResponseMessage res = await AskAsync(owner, planId, sectionId,
            new { fileName = "a.png", contentType = "image/png", fileSizeBytes = 10 });

        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Reason(res)).Should().Be("emailNotConfirmed");
    }

    [Fact]
    public async Task A_confirmed_account_gets_one()
    {
        // The counter-check: the rule must not lock out a real leader who has confirmed.
        (Person owner, Guid planId, Guid sectionId) = await PlanWithSectionAsync(_f);

        (await AskAsync(owner, planId, sectionId,
            new { fileName = "a.png", contentType = "image/png", fileSizeBytes = 10 }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ── declaring nothing ─────────────────────────────────────────────────────

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task A_missing_or_zero_size_is_refused(long size)
    {
        // This walked straight past the quota: the pre-write check was guarded by "if the declared size
        // is more than nothing", so declaring nothing skipped it and reserved nothing, while the slot
        // still accepted up to 10 MB.
        (Person owner, Guid planId, Guid sectionId) = await PlanWithSectionAsync(_f);

        HttpResponseMessage res = await AskAsync(owner, planId, sectionId,
            new { fileName = "a.png", contentType = "image/png", fileSizeBytes = size });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Reason(res)).Should().Be("fileSizeRequired");
    }

    // ── the deployment's own ceiling ──────────────────────────────────────────

    [Fact]
    public async Task The_whole_deployment_has_a_ceiling_of_its_own()
    {
        // Fifty accounts inside their own limits still fill a disk. This is the only one of the three
        // limits that is actually a disk limit.
        await using var f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?>
        {
            ["Uploads:MaxBytesPerPlan"] = "1048576",
            ["Uploads:MaxBytesPerAccount"] = "1048576",
            ["Uploads:MaxBytesTotal"] = "4096",
        });

        (Person first, Guid planA, Guid sectionA) = await PlanWithSectionAsync(f);
        (await AskAsync(first, planA, sectionA,
            new { fileName = "a.png", contentType = "image/png", fileSizeBytes = 4000 }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // A DIFFERENT account, with its own untouched per-account quota.
        (Person second, Guid planB, Guid sectionB) = await PlanWithSectionAsync(f);
        HttpResponseMessage res = await AskAsync(second, planB, sectionB,
            new { fileName = "b.png", contentType = "image/png", fileSizeBytes = 4000 });

        res.StatusCode.Should().Be(HttpStatusCode.InsufficientStorage);
        (await Reason(res)).Should().Be("storageFull");
    }

    // ── racing the check ──────────────────────────────────────────────────────

    [Fact]
    public async Task Two_requests_racing_the_same_quota_cannot_both_win()
    {
        // It was check-then-insert, which is how a quota is overshot by however many callers arrive
        // together. The reservation now happens under advisory locks in one transaction.
        await using var f = new PlanningApiFactory(pg.ConnectionString,
            new Dictionary<string, string?> { ["Uploads:MaxBytesPerPlan"] = "5000" });
        (Person owner, Guid planId, Guid sectionId) = await PlanWithSectionAsync(f);

        // Each wants 3,000 of a 5,000 budget: exactly one may succeed.
        Task<HttpResponseMessage>[] both =
        [
            AskAsync(owner, planId, sectionId, new { fileName = "a.png", contentType = "image/png", fileSizeBytes = 3000 }),
            AskAsync(owner, planId, sectionId, new { fileName = "b.png", contentType = "image/png", fileSizeBytes = 3000 }),
        ];
        HttpResponseMessage[] results = await Task.WhenAll(both);

        results.Count(r => r.StatusCode == HttpStatusCode.OK)
            .Should().Be(1, "one fits in the budget and the other does not");
        results.Count(r => r.StatusCode == HttpStatusCode.RequestEntityTooLarge).Should().Be(1);

        long reserved = await f.DbAsync(db => db.UploadSlots
            .Where(u => u.FactionPlanId == planId)
            .SumAsync(u => u.DeclaredBytes));
        reserved.Should().Be(3000, "only the winner reserved anything");
    }

    // ── the write itself is bounded ───────────────────────────────────────────

    [Fact]
    public async Task Fifty_tiny_slots_filled_at_once_cannot_exceed_the_quota()
    {
        // The hole the pre-release review found. The old code reserved the DECLARED size at issue and
        // then checked the excess after the bytes were down -- and that check cannot run under the
        // reservation's lock. Fifty slots declaring one byte each, filled in parallel with far more,
        // all read a stale total and every one of them passed.
        await using var f = new PlanningApiFactory(pg.ConnectionString, new Dictionary<string, string?>
        {
            ["Uploads:MaxBytesPerPlan"] = "2000",
            ["Uploads:MaxBytesPerAccount"] = "2000",
            ["Uploads:MaxPendingSlotsPerAccount"] = "100",
        });
        (Person owner, Guid planId, Guid sectionId) = await PlanWithSectionAsync(f);

        // Fifty slots, each declaring one byte: 50 bytes reserved against a 2,000-byte budget.
        List<string> urls = [];
        for (int i = 0; i < 50; i++)
        {
            JsonElement slot = await (await AskAsync(owner, planId, sectionId,
                new { fileName = $"f{i}.png", contentType = "image/png", fileSizeBytes = 1 })).JsonAsync();
            urls.Add(slot.GetProperty("presignedPutUrl").GetString()!);
        }

        // All filled at once with 500 bytes each, sent CHUNKED so there is no Content-Length to check.
        //
        // That detail is the whole test. With a Content-Length the request is refused before a byte is
        // written, and an earlier version of this test passed with the write-ceiling removed entirely --
        // it was watching the wrong refusal. A client is free not to send a length, or to send a wrong
        // one, so the bound that matters is the one on the write itself.
        HttpResponseMessage[] results = await Task.WhenAll(urls.Select(u => ChunkedPutAsync(owner, u, 500)));

        results.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.RequestEntityTooLarge,
            "a write is bounded by the size its slot reserved, so none of them can overrun");

        long stored = await f.DbAsync(db => db.UploadSlots
            .Where(u => u.FactionPlanId == planId && u.UsedAt != null)
            .SumAsync(u => u.Bytes ?? 0L));
        stored.Should().Be(0, "nothing was accepted");

        // And nothing was left on the disk by the refusals.
        string planDir = Path.Combine(f.FilesRoot, "plans", planId.ToString("D"));
        long onDisk = Directory.Exists(planDir)
            ? Directory.EnumerateFiles(planDir, "*", SearchOption.AllDirectories).Sum(p => new FileInfo(p).Length)
            : 0;
        onDisk.Should().Be(0);
    }

    [Fact]
    public async Task A_file_the_size_it_said_it_was_is_accepted()
    {
        // The counter-check: bounding the write must not refuse an honest upload.
        (Person owner, Guid planId, Guid sectionId) = await PlanWithSectionAsync(_f);
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

        JsonElement slot = await (await AskAsync(owner, planId, sectionId,
            new { fileName = "ao.png", contentType = "image/png", fileSizeBytes = png.Length })).JsonAsync();

        HttpResponseMessage res = await owner.Client.PutAsync(
            slot.GetProperty("presignedPutUrl").GetString()!, new ByteArrayContent(png));

        res.StatusCode.Should().Be(HttpStatusCode.OK);
        (await res.JsonAsync()).GetProperty("size").GetInt64().Should().Be(png.Length);
    }

    // ── deleting a file gives the space back ──────────────────────────────────

    [Fact]
    public async Task Deleting_a_section_frees_its_files_and_their_quota()
    {
        // The quota message tells the leader to "remove a briefing attachment or a map file and try
        // again". Before this, doing exactly that changed nothing at all, which makes the advice worse
        // than no advice.
        await using var f = new PlanningApiFactory(pg.ConnectionString,
            new Dictionary<string, string?> { ["Uploads:MaxBytesPerPlan"] = "4096" });
        (Person owner, Guid planId, Guid sectionId) = await PlanWithSectionAsync(f);

        JsonElement slot = await (await AskAsync(owner, planId, sectionId,
            new { fileName = "ao.png", contentType = "image/png", fileSizeBytes = 3000 })).JsonAsync();
        string putUrl = slot.GetProperty("presignedPutUrl").GetString()!;
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
        (await owner.Client.PutAsync(putUrl, new ByteArrayContent(png))).StatusCode.Should().Be(HttpStatusCode.OK);

        await owner.Client.PostAsJsonAsync($"api/plans/{planId}/info-sections/{sectionId}/attachments/confirm",
            new { r2Key = slot.GetProperty("r2Key").GetString(), friendlyName = "AO", contentType = "image/png", fileSizeBytes = 12 });

        string key = slot.GetProperty("r2Key").GetString()!;
        string path = Path.Combine(f.FilesRoot, key.Replace('/', Path.DirectorySeparatorChar));
        File.Exists(path).Should().BeTrue();

        (await owner.Client.DeleteAsync($"api/plans/{planId}/info-sections/{sectionId}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        File.Exists(path).Should().BeFalse("the bytes go with the section");
        (await f.DbAsync(db => db.UploadSlots.CountAsync(u => u.FactionPlanId == planId)))
            .Should().Be(0, "and so does the quota charge");

        // Which means the advice in the message now works: there is room again. On a NEW section, since
        // the old one went with the delete.
        Guid replacement = (await (await owner.Client.PostAsJsonAsync(
            $"api/plans/{planId}/info-sections", new { title = "Situation again", bodyMarkdown = "x" })).JsonAsync())
            .GetProperty("id").GetGuid();

        (await AskAsync(owner, planId, replacement,
            new { fileName = "next.png", contentType = "image/png", fileSizeBytes = 3000 }))
            .StatusCode.Should().Be(HttpStatusCode.OK, "the freed space is usable, not just absent from a count");
    }
}
