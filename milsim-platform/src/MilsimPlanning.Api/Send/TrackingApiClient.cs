using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MilsimPlanning.Api.Auth;

namespace MilsimPlanning.Api.Send;

/// <summary>Tuning for <see cref="TrackingApiClient"/>. Tests set the delay to zero.</summary>
public sealed class TrackingApiOptions
{
    /// <summary>Tries for POST /events when Tracking answers 500: the first, then retries.</summary>
    public int CreateEventAttempts { get; set; } = 3;

    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMilliseconds(250);
}

/// <summary>
/// Planning's typed client for BLUFOR Tracking's API (#1048): everything Send to Tracking calls
/// (README section 3, G09). Server to server on loopback (<c>Tracking:BaseUrl</c>, 127.0.0.1:5199).
///
/// <para>Every call takes the sender's <see cref="TrackingToken"/>: the client holds no credential of
/// its own, because the sender is the game's owner and each send runs as them (BUILD-PLAN 3.1 step 7).</para>
///
/// <para><b>WHAT IT CHECKS BEFORE IT SENDS.</b> Tracking's database caps that no route checks first
/// (<see cref="TrackingCaps"/>) answer a bare 500, and one bad roster label fails the whole import. So
/// each call validates its values and throws <see cref="TrackingCapException"/> with every problem,
/// and sends nothing.</para>
///
/// <para><b>RETRY.</b> Only POST /events retries, and only on HTTP 500. That 500 is a race: two games
/// take the same next wire id and one loses on the unique index at SaveChanges, so the loser created
/// nothing and a retry cannot make a second game. A timeout or a dropped connection is NOT retried,
/// because then the first request may have committed. Every other route has no idempotency key
/// (except an order's <c>clientId</c>): the send job reads back before it retries those.</para>
///
/// <para>Errors: 401, 403 and the 4xx rule refusals are <see cref="TrackingApiException"/>; a 5xx or
/// no answer is <see cref="TrackingUnavailableException"/>. The token is never put in a message or log.</para>
/// </summary>
public interface ITrackingApi
{
    // Games
    Task<TrackingEventCreated> CreateEventAsync(TrackingToken token, CreateTrackingEvent request, CancellationToken ct);
    Task<TrackingEventSummary> EditEventAsync(TrackingToken token, Guid eventId, EditTrackingEvent request, CancellationToken ct);
    Task<TrackingEventDetail> GetEventAsync(TrackingToken token, Guid eventId, CancellationToken ct);
    Task<IReadOnlyList<TrackingMine>> GetMineAsync(TrackingToken token, bool includeRemoved, CancellationToken ct);
    Task EndEventAsync(TrackingToken token, Guid eventId, CancellationToken ct);

    // Units and roster
    Task<TrackingUnit> AddUnitAsync(TrackingToken token, Guid eventId, string name, string kind, uint? parentUnitWireId, CancellationToken ct);
    /// <summary>T5. Needs the <c>units.rename</c> feature, which Tracking master does not have yet.</summary>
    Task<TrackingUnit> RenameUnitAsync(TrackingToken token, Guid eventId, uint unitWireId, string name, CancellationToken ct);
    Task<IReadOnlyList<TrackingUnit>> ListUnitsAsync(TrackingToken token, Guid eventId, CancellationToken ct);
    Task<TrackingRosterResult> ImportRosterAsync(TrackingToken token, Guid eventId, IReadOnlyList<TrackingRosterRow> rows, CancellationToken ct);
    Task<IReadOnlyList<TrackingMember>> GetRosterAsync(TrackingToken token, Guid eventId, CancellationToken ct);
    Task<TrackingRevoked> RevokeMemberAsync(TrackingToken token, Guid eventId, uint memberWireId, string? reason, CancellationToken ct);
    /// <summary>Takes a removal back (#1291). Needs the game's admin, which the sender is. A member who is not revoked is a 409.</summary>
    Task UnrevokeMemberAsync(TrackingToken token, Guid eventId, uint memberWireId, CancellationToken ct);
    /// <summary>T11. Needs the <c>members.role</c> feature. Changes the role only: unit and callsign are not in the call.</summary>
    Task SetMemberRoleAsync(TrackingToken token, Guid eventId, uint memberWireId, string role, CancellationToken ct);

    // Map
    Task<TrackingAoConfig> GetAoConfigAsync(TrackingToken token, Guid eventId, CancellationToken ct);
    Task<TrackingAoConfig> SetBoundaryAsync(TrackingToken token, Guid eventId, JsonElement polygon, CancellationToken ct);
    Task<TrackingAoConfig> SetGridAsync(TrackingToken token, Guid eventId, TrackingGrid grid, CancellationToken ct);
    Task<TrackingAoConfig> SetBasemapAsync(TrackingToken token, Guid eventId, TrackingBasemap? basemap, CancellationToken ct);
    Task<TrackingPoi> CreatePoiAsync(TrackingToken token, Guid eventId, CreateTrackingPoi poi, CancellationToken ct);
    Task<TrackingPoiList> ListPoisAsync(TrackingToken token, Guid eventId, uint asMember, CancellationToken ct);
    Task<TrackingZone> CreateZoneAsync(TrackingToken token, Guid eventId, CreateTrackingZone zone, CancellationToken ct);
    Task<TrackingZoneList> ListZonesAsync(TrackingToken token, Guid eventId, CancellationToken ct);

    // The first order, and walk-up codes
    Task<TrackingOrder> CreateOrderAsync(TrackingToken token, Guid eventId, CreateTrackingOrder order, CancellationToken ct);
    Task<TrackingJoinCode> CreateJoinCodeAsync(TrackingToken token, Guid eventId, CreateTrackingJoinCode request, CancellationToken ct);
    Task RevokeJoinCodeAsync(TrackingToken token, Guid codeId, CancellationToken ct);
    Task<IReadOnlyList<TrackingJoinCodeInfo>> ListJoinCodesAsync(TrackingToken token, Guid eventId, CancellationToken ct);

    // The Event briefing (T1). Needs the `events.briefing` feature, which Tracking master does not have yet.
    Task<TrackingBriefingVersion> PutBriefingAsync(TrackingToken token, Guid eventId, IReadOnlyList<BriefingSection> sections,
        IReadOnlyList<Guid> fileIds, CancellationToken ct);
    Task<TrackingBriefingFile> UploadBriefingFileAsync(TrackingToken token, Guid eventId, string fileName, string contentType,
        byte[] content, CancellationToken ct);

    /// <summary>Tracking's /meta feature list; null when Tracking could not be asked.</summary>
    Task<TrackingMetaAnswer?> ReadMetaAsync(CancellationToken ct);

    // The sender's personal API token (#1049). Tracking refuses all three to an API token (403 under
    // /auth), so each takes the sender's interactive SESSION token.
    Task<TrackingApiTokenMade> CreateApiTokenAsync(TrackingToken session, string name, string scope, CancellationToken ct);
    Task<IReadOnlyList<TrackingApiTokenInfo>> ListApiTokensAsync(TrackingToken session, CancellationToken ct);
    Task RevokeApiTokenAsync(TrackingToken session, Guid tokenId, CancellationToken ct);
}

public sealed class TrackingApiClient(HttpClient http, TrackingMeta meta, TrackingApiOptions options) : ITrackingApi
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ── Games ───────────────────────────────────────────────────────────────────────────────────

    public async Task<TrackingEventCreated> CreateEventAsync(TrackingToken token, CreateTrackingEvent r, CancellationToken ct)
    {
        TrackingCapException.ThrowIf([
            TrackingCaps.Required("name", r.Name, TrackingCaps.EventNameMax, "the game a name"),
            TrackingCaps.Optional("location", r.Location, TrackingCaps.LocationMax, "the location"),
            TrackingCaps.Start("startsAt", r.StartsAt),
            string.IsNullOrWhiteSpace(r.Callsign) ? null : TrackingCaps.Callsign("callsign", r.Callsign),
            r.Link is { } l ? TrackingCaps.PlanningLink(l) : null,
        ]);

        int attempts = Math.Max(1, options.CreateEventAttempts);
        for (int attempt = 1; ; attempt++)
        {
            (HttpStatusCode status, string body) = await SendRawAsync(HttpMethod.Post, "events", token, r with { Name = r.Name.Trim() }, ct);
            if (status == HttpStatusCode.InternalServerError && attempt < attempts)
            {
                await Task.Delay(options.RetryDelay * attempt, ct);
                continue;
            }
            return Read<TrackingEventCreated>(status, body);
        }
    }

    public Task<TrackingEventSummary> EditEventAsync(TrackingToken token, Guid eventId, EditTrackingEvent r, CancellationToken ct)
    {
        TrackingCapException.ThrowIf([
            r.Name is null ? null : TrackingCaps.Required("name", r.Name, TrackingCaps.EventNameMax, "the game a name"),
            TrackingCaps.Optional("location", r.Location, TrackingCaps.LocationMax, "the location"),
            r.StartsAt is { } s ? TrackingCaps.Start("startsAt", s) : null,
            r.SessionCount is < 1 ? new CapViolation("sessionCount", 1, "A game has at least one session.") : null,
            r.Link is { } l ? TrackingCaps.PlanningLink(l) : null,
        ]);
        return SendAsync<TrackingEventSummary>(HttpMethod.Put, $"events/{eventId}", token, r, ct);
    }

    public async Task<TrackingUnit> RenameUnitAsync(TrackingToken token, Guid eventId, uint unitWireId, string name, CancellationToken ct)
    {
        TrackingCapException.ThrowIf([TrackingCaps.Required("name", name, TrackingCaps.UnitNameMax, "the unit a name")]);
        await RequireFeatureAsync(TrackingFeatures.UnitsRename, ct);
        return await SendAsync<TrackingUnit>(HttpMethod.Put, $"events/{eventId}/units/{unitWireId}", token, new { name = name.Trim() }, ct);
    }

    public Task<TrackingEventDetail> GetEventAsync(TrackingToken token, Guid eventId, CancellationToken ct) =>
        SendAsync<TrackingEventDetail>(HttpMethod.Get, $"events/{eventId}", token, null, ct);

    public Task<IReadOnlyList<TrackingMine>> GetMineAsync(TrackingToken token, bool includeRemoved, CancellationToken ct) =>
        SendAsync<IReadOnlyList<TrackingMine>>(HttpMethod.Get, includeRemoved ? "events/mine?include=removed" : "events/mine", token, null, ct);

    public Task EndEventAsync(TrackingToken token, Guid eventId, CancellationToken ct) =>
        SendAsync<JsonElement>(HttpMethod.Post, $"events/{eventId}/end", token, null, ct);

    // ── Units and roster ────────────────────────────────────────────────────────────────────────

    public Task<TrackingUnit> AddUnitAsync(TrackingToken token, Guid eventId, string name, string kind, uint? parentUnitWireId, CancellationToken ct)
    {
        TrackingCapException.ThrowIf([
            TrackingCaps.Required("name", name, TrackingCaps.UnitNameMax, "the unit a name"),
            TrackingCaps.OneOf("kind", kind, TrackingCaps.UnitKinds),
        ]);
        return SendAsync<TrackingUnit>(HttpMethod.Post, $"events/{eventId}/units", token,
            new { name = name.Trim(), kind = kind.Trim(), parentUnitWireId }, ct);
    }

    public Task<IReadOnlyList<TrackingUnit>> ListUnitsAsync(TrackingToken token, Guid eventId, CancellationToken ct) =>
        SendAsync<IReadOnlyList<TrackingUnit>>(HttpMethod.Get, $"events/{eventId}/units", token, null, ct);

    /// <summary>
    /// Checks EVERY row first: one unit label over 32 characters fails the whole import in Tracking, so
    /// a bad row is reported here by its position and nothing is sent. Tracking itself reports a bad
    /// email, callsign or role per row and imports the rest; those are checked here too, so the send
    /// check (G01) and the send agree.
    /// </summary>
    public Task<TrackingRosterResult> ImportRosterAsync(TrackingToken token, Guid eventId, IReadOnlyList<TrackingRosterRow> rows, CancellationToken ct)
    {
        var found = new List<CapViolation?>();
        for (int i = 0; i < rows.Count; i++)
        {
            TrackingRosterRow row = rows[i];
            string at = $"rows[{i}]";
            string email = (row.Email ?? "").Trim();
            if (email.Length == 0 || !email.Contains('@')) found.Add(new($"{at}.email", null, "A roster row needs an email address."));
            else if (email.Length > TrackingCaps.EmailMax) found.Add(new($"{at}.email", TrackingCaps.EmailMax, $"An email can be at most {TrackingCaps.EmailMax} characters."));
            found.Add(TrackingCaps.Callsign($"{at}.callsign", row.Callsign));
            found.Add(TrackingCaps.Optional($"{at}.unit", row.Unit, TrackingCaps.UnitLabelMax, "a unit label") is { } v
                ? v with { Message = $"A unit label can be at most {TrackingCaps.UnitLabelMax} characters, or Tracking fails the whole import." }
                : null);
            found.Add(TrackingCaps.OneOf($"{at}.role", row.Role, TrackingCaps.Roles));
        }
        TrackingCapException.ThrowIf(found);
        return SendAsync<TrackingRosterResult>(HttpMethod.Post, $"events/{eventId}/roster", token,
            new { rows = rows.Select(r => r with { Email = r.Email.Trim(), Callsign = r.Callsign.Trim() }) }, ct);
    }

    public Task<IReadOnlyList<TrackingMember>> GetRosterAsync(TrackingToken token, Guid eventId, CancellationToken ct) =>
        SendAsync<IReadOnlyList<TrackingMember>>(HttpMethod.Get, $"events/{eventId}/roster", token, null, ct);

    public async Task SetMemberRoleAsync(TrackingToken token, Guid eventId, uint memberWireId, string role, CancellationToken ct)
    {
        TrackingCapException.ThrowIf([TrackingCaps.OneOf("role", role, TrackingCaps.Roles)]);
        await RequireFeatureAsync(TrackingFeatures.MembersRole, ct);
        await SendAsync<JsonElement?>(HttpMethod.Put, $"events/{eventId}/members/{memberWireId}/role", token, new { role }, ct);
    }

    public Task<TrackingRevoked> RevokeMemberAsync(TrackingToken token, Guid eventId, uint memberWireId, string? reason, CancellationToken ct)
    {
        TrackingCapException.ThrowIf([TrackingCaps.Optional("reason", reason, 500, "the reason")]);
        return SendAsync<TrackingRevoked>(HttpMethod.Post, $"events/{eventId}/members/{memberWireId}/revoke", token, new { reason }, ct);
    }

    public async Task UnrevokeMemberAsync(TrackingToken token, Guid eventId, uint memberWireId, CancellationToken ct) =>
        await SendAsync<JsonElement?>(HttpMethod.Post, $"events/{eventId}/members/{memberWireId}/unrevoke", token, null, ct);

    // ── Map ─────────────────────────────────────────────────────────────────────────────────────

    public Task<TrackingAoConfig> GetAoConfigAsync(TrackingToken token, Guid eventId, CancellationToken ct) =>
        SendAsync<TrackingAoConfig>(HttpMethod.Get, $"events/{eventId}/ao-config", token, null, ct);

    public Task<TrackingAoConfig> SetBoundaryAsync(TrackingToken token, Guid eventId, JsonElement polygon, CancellationToken ct) =>
        SendAsync<TrackingAoConfig>(HttpMethod.Put, $"events/{eventId}/boundary", token, polygon, ct);

    public Task<TrackingAoConfig> SetGridAsync(TrackingToken token, Guid eventId, TrackingGrid grid, CancellationToken ct) =>
        SendAsync<TrackingAoConfig>(HttpMethod.Put, $"events/{eventId}/grid", token, grid, ct);

    /// <summary>A null base layer clears it. <c>Attested</c> must be true: Tracking records who attested the imagery.</summary>
    public Task<TrackingAoConfig> SetBasemapAsync(TrackingToken token, Guid eventId, TrackingBasemap? basemap, CancellationToken ct) =>
        // A cleared base layer is the JSON value null, which is a body; no body at all is a refused request.
        SendAsync<TrackingAoConfig>(HttpMethod.Put, $"events/{eventId}/basemap", token, (object?)basemap ?? JsonDocument.Parse("null").RootElement, ct);

    public Task<TrackingPoi> CreatePoiAsync(TrackingToken token, Guid eventId, CreateTrackingPoi poi, CancellationToken ct)
    {
        TrackingCapException.ThrowIf([
            TrackingCaps.Optional("name", poi.Name, TrackingCaps.LabelMax, "a point's name"),
            TrackingCaps.OneOf("audienceScope", poi.AudienceScope, TrackingCaps.AudienceScopes),
            AudienceUnit("audienceUnitWireId", poi.AudienceScope, poi.AudienceUnitWireId),
        ]);
        return SendAsync<TrackingPoi>(HttpMethod.Post, $"events/{eventId}/pois", token, poi, ct);
    }

    public Task<TrackingPoiList> ListPoisAsync(TrackingToken token, Guid eventId, uint asMember, CancellationToken ct) =>
        SendAsync<TrackingPoiList>(HttpMethod.Get, $"events/{eventId}/pois?asMember={asMember}", token, null, ct);

    public Task<TrackingZone> CreateZoneAsync(TrackingToken token, Guid eventId, CreateTrackingZone zone, CancellationToken ct)
    {
        TrackingCapException.ThrowIf([
            TrackingCaps.OneOf("type", zone.Type, TrackingCaps.ZoneTypes),
            TrackingCaps.Optional("label", zone.Label, TrackingCaps.LabelMax, "a zone's label"),
        ]);
        return SendAsync<TrackingZone>(HttpMethod.Post, $"events/{eventId}/zones", token, zone, ct);
    }

    public Task<TrackingZoneList> ListZonesAsync(TrackingToken token, Guid eventId, CancellationToken ct) =>
        SendAsync<TrackingZoneList>(HttpMethod.Get, $"events/{eventId}/zones", token, null, ct);

    // ── Order and codes ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>ClientId</c> is Tracking's idempotency key for orders: a repeat of an order already stored
    /// answers 200 with that order and makes no second one. The send job should always set it.
    /// </summary>
    public Task<TrackingOrder> CreateOrderAsync(TrackingToken token, Guid eventId, CreateTrackingOrder order, CancellationToken ct)
    {
        TrackingCapException.ThrowIf([
            TrackingCaps.Required("text", order.Text, TrackingCaps.OrderTextMax, "the order text"),
            TrackingCaps.Optional("clientId", order.ClientId, TrackingCaps.ClientIdMax, "the client id"),
            TrackingCaps.OneOf("audienceScope", order.AudienceScope, TrackingCaps.AudienceScopes),
            AudienceUnit("audienceUnitWireId", order.AudienceScope, order.AudienceUnitWireId),
        ]);
        return SendAsync<TrackingOrder>(HttpMethod.Post, $"events/{eventId}/orders", token, order with { Text = order.Text.Trim() }, ct);
    }

    public Task<TrackingJoinCode> CreateJoinCodeAsync(TrackingToken token, Guid eventId, CreateTrackingJoinCode request, CancellationToken ct)
    {
        TrackingCapException.ThrowIf([
            TrackingCaps.OneOf("kind", request.Kind, ["invite", "gate"]),
            request.MaxUses is { } n && (n < 1 || n > TrackingCaps.JoinCodeMaxUses)
                ? new CapViolation("maxUses", TrackingCaps.JoinCodeMaxUses, $"A code takes 1 to {TrackingCaps.JoinCodeMaxUses} uses. Tracking would cut a larger number without saying so.")
                : null,
            request.Role is null ? null : TrackingCaps.OneOf("role", request.Role, TrackingCaps.Roles),
        ]);
        return SendAsync<TrackingJoinCode>(HttpMethod.Post, $"events/{eventId}/join-codes", token, request, ct);
    }

    public Task<IReadOnlyList<TrackingJoinCodeInfo>> ListJoinCodesAsync(TrackingToken token, Guid eventId, CancellationToken ct) =>
        SendAsync<IReadOnlyList<TrackingJoinCodeInfo>>(HttpMethod.Get, $"events/{eventId}/join-codes", token, null, ct);

    public Task RevokeJoinCodeAsync(TrackingToken token, Guid codeId, CancellationToken ct) =>
        SendAsync<JsonElement?>(HttpMethod.Delete, $"join-codes/{codeId}", token, null, ct);

    // ── Briefing (T1) ───────────────────────────────────────────────────────────────────────────

    public async Task<TrackingBriefingVersion> PutBriefingAsync(TrackingToken token, Guid eventId,
        IReadOnlyList<BriefingSection> sections, IReadOnlyList<Guid> fileIds, CancellationToken ct)
    {
        var found = new List<CapViolation?>();
        for (int i = 0; i < sections.Count; i++)
        {
            found.Add(TrackingCaps.Required($"sections[{i}].title", sections[i].Title, TrackingCaps.BriefingTitleMax, "the section a title"));
            if ((sections[i].BodyMarkdown ?? "").Length > TrackingCaps.BriefingBodyMax)
                found.Add(new($"sections[{i}].bodyMarkdown", TrackingCaps.BriefingBodyMax, $"A section can be at most {TrackingCaps.BriefingBodyMax:N0} characters."));
            found.Add(TrackingCaps.OneOf($"sections[{i}].audience", sections[i].Audience, ["all", "leaders"]));
        }
        TrackingCapException.ThrowIf(found);
        await RequireFeatureAsync(TrackingFeatures.Briefing, ct);
        return await SendAsync<TrackingBriefingVersion>(HttpMethod.Put, $"events/{eventId}/briefing", token,
            new
            {
                sections = sections.Select((s, i) => new { order = i + 1, title = s.Title.Trim(), bodyMarkdown = s.BodyMarkdown, audience = s.Audience.ToLowerInvariant() }),
                // Tracking reads `files`, a list of { id, audience } (airsoft-app Briefing.cs, PutBriefing). It ignores an
                // unknown name, so the old `fileIds` list published every version with no files. Planning sends only the
                // files of sections for everyone (SendJobExecutor.BriefingAsync), so each file is "all".
                files = fileIds.Select(id => new { id, audience = "all" }),
            }, ct);
    }

    public async Task<TrackingBriefingFile> UploadBriefingFileAsync(TrackingToken token, Guid eventId, string fileName, string contentType,
        byte[] content, CancellationToken ct)
    {
        TrackingCapException.ThrowIf([
            content.LongLength > TrackingCaps.BriefingFileMax
                ? new CapViolation("file", (int)(TrackingCaps.BriefingFileMax / (1024 * 1024)), "A briefing file can be at most 25 MB.") : null,
            content.Length == 0 ? new CapViolation("file", null, "The file is empty.") : null,
        ]);
        await RequireFeatureAsync(TrackingFeatures.Briefing, ct);
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        form.Add(file, "file", fileName);
        (HttpStatusCode status, string body) = await SendRawAsync(HttpMethod.Post, $"events/{eventId}/briefing/files", token, form, ct);
        return Read<TrackingBriefingFile>(status, body);
    }

    public Task<TrackingMetaAnswer?> ReadMetaAsync(CancellationToken ct) => meta.ReadAsync(ct);

    // ── The sender's API token (#1049) ──────────────────────────────────────────────────────────

    /// <summary>
    /// Tracking allows 50 active tokens for each account. Its refusal is a 400 with only an error text
    /// ("you already have 50 active tokens; revoke one first") and no reason, so that text is turned
    /// into the reason <c>tokenLimit</c> here, and nobody downstream has to match a sentence.
    /// </summary>
    public async Task<TrackingApiTokenMade> CreateApiTokenAsync(TrackingToken session, string name, string scope, CancellationToken ct)
    {
        TrackingCapException.ThrowIf([
            TrackingCaps.Required("name", name, TrackingCaps.TokenNameMax, "the token a name"),
            TrackingCaps.OneOf("scope", scope, ["read", "write"]),
        ]);
        try
        {
            return await SendAsync<TrackingApiTokenMade>(HttpMethod.Post, "auth/tokens", session, new { name = name.Trim(), scope = scope.Trim().ToLowerInvariant() }, ct);
        }
        catch (TrackingApiException ex) when (ex is { Status: 400, Reason: null } && ex.Message.Contains("active tokens", StringComparison.OrdinalIgnoreCase))
        {
            throw new TrackingApiException(400, "tokenLimit", ex.Message);
        }
    }

    public Task<IReadOnlyList<TrackingApiTokenInfo>> ListApiTokensAsync(TrackingToken session, CancellationToken ct) =>
        SendAsync<IReadOnlyList<TrackingApiTokenInfo>>(HttpMethod.Get, "auth/tokens", session, null, ct);

    public Task RevokeApiTokenAsync(TrackingToken session, Guid tokenId, CancellationToken ct) =>
        SendAsync<JsonElement?>(HttpMethod.Delete, $"auth/tokens/{tokenId}", session, null, ct);

    // ── Plumbing ────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A briefing call on a Tracking that does not list the feature would 404 and look like a missing
    /// game. So ask /meta first: refuse as "not supported" when it answered without the feature, and as
    /// "unavailable" when it could not be asked, because those two need different words.
    /// </summary>
    private async Task RequireFeatureAsync(string feature, CancellationToken ct)
    {
        TrackingMetaAnswer? answer = await meta.ReadAsync(ct)
            ?? throw new TrackingUnavailableException("BLUFOR Tracking did not answer /meta.");
        if (!answer.Features.Contains(feature, StringComparer.OrdinalIgnoreCase)) throw new TrackingFeatureMissingException(feature);
    }

    private static CapViolation? AudienceUnit(string field, string scope, uint? unit) =>
        !string.Equals(scope, "Faction", StringComparison.OrdinalIgnoreCase) && unit is null
            ? new(field, null, $"A {scope.ToLowerInvariant()} audience needs the unit.")
            : null;

    private async Task<T> SendAsync<T>(HttpMethod method, string path, TrackingToken token, object? body, CancellationToken ct)
    {
        (HttpStatusCode status, string text) = await SendRawAsync(method, path, token, body, ct);
        return Read<T>(status, text);
    }

    private async Task<(HttpStatusCode Status, string Body)> SendRawAsync(HttpMethod method, string path, TrackingToken token, object? body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Bearer);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body is HttpContent content) req.Content = content;
        else if (body is not null) req.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
        try
        {
            using HttpResponseMessage res = await http.SendAsync(req, ct);
            return (res.StatusCode, await res.Content.ReadAsStringAsync(ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new TrackingUnavailableException("BLUFOR Tracking did not answer.", ex);
        }
    }

    private static T Read<T>(HttpStatusCode status, string body)
    {
        int code = (int)status;
        if (code >= 500) throw new TrackingUnavailableException($"BLUFOR Tracking answered {code}.");
        if (code >= 400)
        {
            string? reason = null, error = null;
            try
            {
                using JsonDocument doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    reason = doc.RootElement.TryGetProperty("reason", out JsonElement r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
                    error = doc.RootElement.TryGetProperty("error", out JsonElement e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
                }
            }
            catch (JsonException) { /* a refusal with no JSON body still carries its status */ }
            throw new TrackingApiException(code, reason ?? (code == 401 ? "unauthorized" : code == 403 ? "forbidden" : code == 404 ? "notFound" : null),
                error ?? $"BLUFOR Tracking refused the request ({code}).");
        }
        if (string.IsNullOrWhiteSpace(body)) return default!;
        try
        {
            return JsonSerializer.Deserialize<T>(body, Json) ?? throw new TrackingUnavailableException("BLUFOR Tracking sent an unreadable answer.");
        }
        catch (JsonException ex)
        {
            throw new TrackingUnavailableException("BLUFOR Tracking sent an unreadable answer.", ex);
        }
    }
}
