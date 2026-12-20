using System.Net;
using System.Text.Json.Serialization;
using MilsimPlanning.Api.Auth;

namespace MilsimPlanning.Api.Accounts;

/// <summary>One account deleted in BLUFOR Tracking. <see cref="Seq"/> is the feed cursor.</summary>
public sealed record TrackingDeletion(
    [property: JsonPropertyName("seq")] long Seq,
    [property: JsonPropertyName("userId")] Guid UserId,
    [property: JsonPropertyName("deletedAt")] DateTimeOffset DeletedAt);

/// <summary>One page of Tracking's deleted-account feed. Pass <see cref="Next"/> back as the next cursor.</summary>
public sealed record TrackingDeletionPage(
    [property: JsonPropertyName("items")] IReadOnlyList<TrackingDeletion> Items,
    [property: JsonPropertyName("next")] long Next);

public interface ITrackingDeletionFeed
{
    /// <summary>
    /// The deletions after <paramref name="after"/>. Null when Tracking has the feed off or does not have
    /// it (404). Throws <see cref="TrackingUnavailableException"/> when Tracking refuses the key or cannot
    /// answer.
    /// </summary>
    Task<TrackingDeletionPage?> ReadAsync(long after, CancellationToken ct);
}

/// <summary>
/// Tracking's <c>GET /internal/planning/account-deletions</c> (airsoft-app AccountDeletionFeed), on
/// loopback like every other call to Tracking. The route takes no user token: it takes the shared key
/// <c>Tracking:AccountFeedKey</c> in <c>X-Planning-Feed-Key</c>. The key never goes to a log.
/// </summary>
public sealed class TrackingDeletionFeed(HttpClient http, IConfiguration cfg) : ITrackingDeletionFeed
{
    public const string Route = "internal/planning/account-deletions";
    public const string KeyHeader = "X-Planning-Feed-Key";
    public const string KeyConfig = "Tracking:AccountFeedKey";

    public async Task<TrackingDeletionPage?> ReadAsync(long after, CancellationToken ct)
    {
        string? key = cfg[KeyConfig]?.Trim();
        if (string.IsNullOrEmpty(key)) return null;

        using var req = new HttpRequestMessage(HttpMethod.Get, $"{Route}?after={after}");
        req.Headers.Add(KeyHeader, key);
        HttpResponseMessage res;
        try
        {
            res = await http.SendAsync(req, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new TrackingUnavailableException("BLUFOR Tracking did not answer.", ex);
        }

        using (res)
        {
            if (res.StatusCode == HttpStatusCode.NotFound) return null;
            if (res.StatusCode == HttpStatusCode.Unauthorized)
                throw new TrackingUnavailableException("BLUFOR Tracking refused the account feed key. The two servers have different keys.");
            if (!res.IsSuccessStatusCode)
                throw new TrackingUnavailableException($"BLUFOR Tracking answered {(int)res.StatusCode}.");
            return await res.Content.ReadFromJsonAsync<TrackingDeletionPage>(ct)
                   ?? throw new TrackingUnavailableException("BLUFOR Tracking sent an unreadable answer.");
        }
    }
}

/// <summary>
/// Erases the Planning half of every account deleted in BLUFOR Tracking (#1127).
///
/// <para><b>Why.</b> Planning has no accounts of its own, so a person who deletes their account in the
/// Tracking app never visits Planning to delete it here. Before this poller, their Planning row (email,
/// roster links, AI-assistant tokens and call records) stayed until a session got a 401, and a person who
/// left never sends one. Now Planning reads Tracking's deleted-account feed and runs the same erase as
/// Settings, Delete account (<see cref="AccountDeletionService.EraseAsync"/>).</para>
///
/// <para><b>The cursor.</b> It lives in memory and starts at 0. Every <see cref="RescanEvery"/> the poller
/// reads the whole feed again from 0, for two reasons. Tracking's sequence can commit out of order, so the
/// cursor can pass a row that appears later. And a failed erase must be tried again. Erase is a no-op for
/// an account Planning does not have, and the feed holds 30 days, so a full read is cheap.</para>
///
/// <para>Off when <c>Tracking:AccountFeedKey</c> is not set, or when Tracking answers 404.</para>
/// </summary>
public sealed class AccountDeletionPoller(
    IServiceProvider services,
    ITrackingDeletionFeed feed,
    TimeProvider clock,
    IConfiguration cfg,
    ILogger<AccountDeletionPoller> log) : BackgroundService
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan RescanEvery = TimeSpan.FromHours(1);

    private long _cursor;
    private DateTimeOffset _lastFullRead = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(cfg[TrackingDeletionFeed.KeyConfig]))
        {
            log.LogInformation("Account deletion poller is off: {Key} is not set.", TrackingDeletionFeed.KeyConfig);
            return;
        }

        // Said once, so an operator can SEE the poller is on. Silence used to be the only sign of "on",
        // and silence is also what a stuck or missing poller looks like (#1127). Never names the key.
        log.LogInformation("Account deletion poller is on: it reads the BLUFOR Tracking deleted-account feed every {Minutes} minute(s).", Every.TotalMinutes);

        using PeriodicTimer timer = new(Every, clock);
        try
        {
            do
            {
                try
                {
                    await PollOnceAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // One bad poll must not stop the next one. The next full read retries everything.
                    log.LogWarning(ex, "Account deletion poll failed.");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// Reads every page from the cursor (or from 0 when a full read is due) and erases each account.
    /// Returns how many Planning accounts it erased. Null when the feed is off.
    /// </summary>
    public async Task<int?> PollOnceAsync(CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        if (now - _lastFullRead >= RescanEvery)
        {
            _cursor = 0;
            _lastFullRead = now;
        }

        int erased = 0;
        while (true)
        {
            TrackingDeletionPage? page = await feed.ReadAsync(_cursor, ct);
            if (page is null) return null;
            foreach (TrackingDeletion d in page.Items)
            {
                if (await EraseOneAsync(d.UserId, ct)) erased++;
            }
            // Move the cursor only after the page is erased: a crash halfway reads the page again.
            if (page.Items.Count == 0 || page.Next <= _cursor) return erased;
            _cursor = page.Next;
        }
    }

    private async Task<bool> EraseOneAsync(Guid accountId, CancellationToken ct)
    {
        // A fresh scope per account: one DbContext per erase, as for a request.
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        bool done = await scope.ServiceProvider.GetRequiredService<AccountDeletionService>().EraseAsync(accountId, ct);
        if (done) log.LogInformation("Erased Planning account {AccountId}: it was deleted in BLUFOR Tracking.", accountId);
        return done;
    }
}
