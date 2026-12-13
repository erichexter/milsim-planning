using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Recruiting;

/// <summary>
/// #1385: the join pages (P04) and the player page show "Get BLUFOR Tracking" with the App Store and Google Play
/// links. The links are the SAME settings the player email uses (Send:AppStoreUrl, Send:PlayStoreUrl), read through
/// one rule. A link that is missing or not https gives no links at all, never a broken one, and a code in the log.
/// </summary>
public class StoreLinksTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>
{
    private static async Task<JsonElement> GetAsync(PlanningApiFactory f)
    {
        HttpResponseMessage res = await f.CreateClient().GetAsync("api/store-links");
        res.StatusCode.Should().Be(HttpStatusCode.OK, "a player who is not signed in sees the join page too");
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task The_configured_links_come_back_without_a_sign_in()
    {
        await using var f = new PlanningApiFactory(pg.ConnectionString);
        JsonElement links = await GetAsync(f);
        links.GetProperty("appStore").GetString().Should().Be("https://apps.example.invalid/blufor");
        links.GetProperty("playStore").GetString().Should().Be("https://play.example.invalid/blufor");
        f.Logs.Lines.Should().NotContain(l => l.Contains("storeLinks.notConfigured"));
    }

    [Theory]
    [InlineData("", "https://play.example.invalid/blufor")]
    [InlineData("https://apps.example.invalid/blufor", "")]
    [InlineData("http://apps.example.invalid/blufor", "https://play.example.invalid/blufor")]
    [InlineData("javascript:alert(1)", "https://play.example.invalid/blufor")]
    public async Task A_missing_or_unsafe_link_gives_no_links_and_logs_a_code(string apple, string play)
    {
        await using var f = new PlanningApiFactory(pg.ConnectionString,
            new Dictionary<string, string?> { ["Send:AppStoreUrl"] = apple, ["Send:PlayStoreUrl"] = play });
        JsonElement links = await GetAsync(f);
        links.GetProperty("appStore").ValueKind.Should().Be(JsonValueKind.Null);
        links.GetProperty("playStore").ValueKind.Should().Be(JsonValueKind.Null);
        f.Logs.Lines.Should().Contain(l => l.Contains("storeLinks.notConfigured"));
    }
}
