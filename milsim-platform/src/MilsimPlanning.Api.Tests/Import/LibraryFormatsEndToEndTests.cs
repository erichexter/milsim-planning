using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Import;

/// <summary>
/// #1000: the formats from #997, #998 and #999 flow through the API unchanged, end to end.
///
/// <para>The library has its own tests. These run the SAME fixtures through the real HTTP routes
/// and into Postgres, because a format that parses in a unit test and dies on upload has not
/// landed for anybody.</para>
/// </summary>
public class LibraryFormatsEndToEndTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    /// <summary>The library's own fixtures, copied next to the test binary by its project.</summary>
    private static string FixturePath(string name)
    {
        string here = AppContext.BaseDirectory;
        string candidate = Path.Combine(here, "..", "..", "..", "..",
            "MilsimPlanning.Import.Tests", "Fixtures", name);
        return Path.GetFullPath(candidate);
    }

    private async Task<JsonElement> UploadAsync(string fixture)
    {
        string path = FixturePath(fixture);
        File.Exists(path).Should().BeTrue($"the fixture {fixture} has to exist for this test to mean anything");

        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(await File.ReadAllBytesAsync(path));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        content.Add(file, "file", fixture);

        HttpResponseMessage res = await _owner.Client.PostAsync($"api/plans/{_planId}/import/preview", content);
        res.StatusCode.Should().Be(HttpStatusCode.OK, "{0} must parse through the upload route", fixture);
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task CommitAsync(JsonElement preview)
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/import/commit", preview);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_ticket_export_imports_and_no_payment_data_lands()
    {
        JsonElement preview = await UploadAsync("kestrel-ridge-tickets.csv");

        int players = preview.GetProperty("players").GetArrayLength();
        players.Should().BeGreaterThan(50, "the fixture has 300 rows; a handful would mean it barely parsed");

        await CommitAsync(preview);

        var rows = await _f.DbAsync(async db => await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == _planId).ToListAsync());
        rows.Should().NotBeEmpty();

        /* THE WHOLE ROSTER AS TEXT must not contain a price, a card or a billing address. The
         * fixture carries all three, so this can actually fail. */
        string everything = JsonSerializer.Serialize(rows);
        everything.Should().NotContain("95.00", "a price is not on the roster");
        everything.Should().NotContain("4242", "a card number is not on the roster, even masked");
        everything.Should().NotContain("Example Road", "a billing address is not on the roster");
        everything.Should().NotContain("TK-20001", "an order number belongs to the ticket vendor");
    }

    [Fact]
    public async Task A_Facebook_going_list_imports_as_places_to_claim()
    {
        /* #997. A pasted "Going" list is names only, so every row becomes a place to claim. That
         * is the case #1000's claim links exist for. */
        string text = await File.ReadAllTextAsync(FixturePath("facebook-going.txt"));

        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/import/preview-text", new { text });
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement preview = await res.Content.ReadFromJsonAsync<JsonElement>();

        int players = preview.GetProperty("players").GetArrayLength();
        players.Should().BeGreaterThan(10, "the fixture lists dozens of names");

        HttpResponseMessage commit = await _owner.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/import/commit", preview);
        commit.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement result = await commit.Content.ReadFromJsonAsync<JsonElement>();

        result.GetProperty("placesToClaim").GetInt32().Should().BeGreaterThan(10,
            "names with no address become places to claim, each with its own link");
        result.GetProperty("links").GetArrayLength()
            .Should().Be(result.GetProperty("placesToClaim").GetInt32(), "one link per place");
    }

    [Fact]
    public async Task A_Google_Form_export_imports_without_the_phone_number()
    {
        // #998. The fixture has a Phone column, which the roster is not allowed to hold.
        JsonElement preview = await UploadAsync("google-form.csv");
        await CommitAsync(preview);

        var rows = await _f.DbAsync(async db => await db.EventPlayers.AsNoTracking()
            .Where(p => p.FactionPlanId == _planId).ToListAsync());

        rows.Should().NotBeEmpty();
        rows.Select(r => r.Email).Should().Contain("ava.brennan@example.com");
        JsonSerializer.Serialize(rows).Should().NotContain("555-010", "a phone number is not on the roster");
    }
}
