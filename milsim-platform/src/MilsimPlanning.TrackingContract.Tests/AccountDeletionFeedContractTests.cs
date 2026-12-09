using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using MilsimPlanning.Api.Accounts;
using MilsimPlanning.Api.Auth;
using Xunit;

namespace MilsimPlanning.TrackingContract.Tests;

/// <summary>One real Tracking server for the feed tests below.</summary>
public sealed class FeedServer : IAsyncLifetime
{
    public RealTracking Server { get; } = new();
    public Task InitializeAsync() => Server.StartAsync();
    public Task DisposeAsync() => Server.StopAsync();
}

/// <summary>
/// #1127. Planning's <see cref="TrackingDeletionFeed"/> client against the real Tracking feed. An account
/// deleted in Tracking must come back to Planning by id. A control account that is not deleted must not.
/// </summary>
public class AccountDeletionFeedContractTests(FeedServer feed) : IClassFixture<FeedServer>
{
    private TrackingDeletionFeed Client(string key) =>
        new(new HttpClient(feed.Server.Server.CreateHandler()) { BaseAddress = new Uri("http://localhost/") },
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [TrackingDeletionFeed.KeyConfig] = key }).Build());

    private HttpClient As(string token)
    {
        HttpClient c = feed.Server.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    private async Task<Guid> IdOfAsync(string token) =>
        (await As(token).GetFromJsonAsync<JsonElement>("/me")).GetProperty("userId").GetGuid();

    [Fact]
    public async Task A_Tracking_delete_reaches_Planning_by_id_and_a_control_account_does_not()
    {
        (_, string goneToken) = await feed.Server.SenderAsync();
        (_, string stayToken) = await feed.Server.SenderAsync();
        Guid goneId = await IdOfAsync(goneToken);
        Guid stayId = await IdOfAsync(stayToken);

        (await As(goneToken).DeleteAsync("/auth/account")).IsSuccessStatusCode.Should().BeTrue();

        TrackingDeletionFeed client = Client(RealTracking.FeedKey);
        var ids = new List<Guid>();
        long after = 0;
        while (true)
        {
            TrackingDeletionPage? page = await client.ReadAsync(after, CancellationToken.None);
            page.Should().NotBeNull("the real server has the feed on");
            ids.AddRange(page!.Items.Select(i => i.UserId));
            if (page.Items.Count == 0) break;
            after = page.Next;
        }

        ids.Should().Contain(goneId);
        ids.Should().NotContain(stayId);
        (await As(stayToken).GetAsync("/me")).IsSuccessStatusCode.Should().BeTrue("the control account still works");
    }

    [Fact]
    public async Task A_wrong_key_is_refused_and_the_right_key_is_let_in()
    {
        Func<Task> wrong = () => Client(RealTracking.FeedKey + "x").ReadAsync(0, CancellationToken.None);
        await wrong.Should().ThrowAsync<TrackingUnavailableException>();
        (await Client(RealTracking.FeedKey).ReadAsync(0, CancellationToken.None)).Should().NotBeNull();
    }
}
