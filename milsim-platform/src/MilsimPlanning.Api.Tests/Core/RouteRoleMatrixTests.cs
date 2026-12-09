using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Core;

/// <summary>
/// Every plan route, walked by every role (#974).
///
/// WHY THIS EXISTS. The test that claimed this before was called
/// <c>A_stranger_gets_404_on_every_plan_route</c> and checked four routes out of forty. It never
/// failed; it could not see the other thirty-six, and the name made the surface look covered.
///
/// THE ROUTES COME FROM THE APPLICATION, read out of <see cref="EndpointDataSource"/> — the same
/// routing table the server answers from — so a route added next month is in the matrix the day it
/// is added and nobody has to remember this file exists.
///
/// WHAT "REFUSED" MEANS, AND WHY IT MATTERS (Wolf, review of #1104). My first version filled
/// sub-resource ids with random GUIDs and sent <c>{}</c> as every body, then accepted "not 2xx" as a
/// refusal. Both are holes: a route whose section id does not exist answers 404 because the SECTION
/// is missing, and a route with a validated body answers 400 before authorization is consulted. A
/// missing <c>RequireAsync</c> on either kind would have stayed green.
///
/// So this seeds REAL sub-resources, sends a VALID body for every mutating route, and counts only
/// 403 and 404 as a refusal. A 400 now means the request got past the access check to validation,
/// which is a failure, not a pass.
///
/// WHY NOT A FULL EXPECTATION TABLE. The role a route needs is decided inside the services, not
/// declared on the endpoint, so a per-route table here would be a second copy of the authorization
/// rules and would drift. Two claims are asserted instead:
///
///   * A STRANGER — no role at all — is refused on every route, without exception. Universal.
///   * A ROSTERED NON-STAFF member is refused on every route EXCEPT a named few. That list is
///     checked in both directions: each route on it must actually succeed for a player, so the list
///     cannot rot by over-listing, and anything off it must refuse.
///
/// AND THERE ARE CONTROLS, because "nobody can do anything" is not security. An owner must succeed
/// where the stranger was refused, and a co-leader must be able to change things.
/// </summary>
public class RouteRoleMatrixTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private PlanningApiFactory _f = null!;

    public Task InitializeAsync()
    {
        _f = new PlanningApiFactory(pg.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private sealed record Route(string Verb, string Template)
    {
        public bool Mutates => Verb is "POST" or "PUT" or "PATCH" or "DELETE";
        public string Key => $"{Verb} {Template}";
        public override string ToString() => Key;
    }

    /// <summary>The Tracking game the owner owns in the fake, for the {gameId} routes (#1053).</summary>
    private static readonly Guid OwnedGameId = Guid.Parse("7a3e0c41-5b2d-4f8e-9c61-0d2b8e4f1a53");

    /// <summary>A plan with one of everything, so no route is refused merely because its row is absent.</summary>
    private sealed record Seed(
        Guid PlanId, Person Owner, Guid SectionId, Guid AttachmentId, Guid MapId,
        Guid ChangeRequestId, Guid PlatoonId, Guid SquadId, Guid PlayerRowId, Person Player,
        /// <summary>A co-leader who really is on this plan, for the {accountId} routes (#1010).</summary>
        Guid CoLeaderAccountId,
        /// <summary>A sent announcement, for the per-recipient results route (#1034).</summary>
        Guid BlastId,
        /// <summary>A radio net, for the {netId} routes (#1032).</summary>
        Guid NetId,
        /// <summary>A second plan the owner leads, to copy from (#1039).</summary>
        Guid CopySourceId,
        /// <summary>Map features for the {zoneId}/{structureId}/{streetId} routes (#1028). Routes and points use wire id 1.</summary>
        Guid MapZoneId, Guid MapStructureId, Guid MapStreetId);

    private List<Route> PlanRoutes()
    {
        var source = _f.Services.GetRequiredService<EndpointDataSource>();
        var routes = new List<Route>();
        foreach (var endpoint in source.Endpoints.OfType<RouteEndpoint>())
        {
            string template = endpoint.RoutePattern.RawText ?? "";
            if (!template.Contains("{planId", StringComparison.OrdinalIgnoreCase)) continue;
            var verbs = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? new[] { "GET" };
            foreach (string verb in verbs) routes.Add(new Route(verb, template));
        }
        // give-up-place ends the player's place, so every route after it would answer 404 for a reason that has
        // nothing to do with access. It must come LAST (it used to, by luck of its name; /visit sorts after it).
        return routes.DistinctBy(r => r.Key)
            .OrderBy(r => r.Key.EndsWith("/give-up-place", StringComparison.Ordinal))
            .ThenBy(r => r.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Real rows for every id a route can ask for. Seeded through the API where there is an endpoint
    /// for it and through the database where there is not, which is how the other fixtures do it.
    /// </summary>
    private async Task<Seed> SeedAsync()
    {
        // The owner's own Tracking games (#1050): send/games asks Tracking for them, so Tracking must answer.
        // One game the owner owns, with an empty roster, for the {gameId} merge preview (#1053). With no
        // such game the owner gets 400 "notYourGame" too, and a 400 for everyone proves no refusal.
        _f.TrackingApi.On("GET events/mine", 200, $$"""
            [{"id":"{{OwnedGameId}}","wireId":7,"name":"OP: KESTREL RIDGE","location":null,"startsAt":"2026-12-12T15:00:00Z","state":"Draft",
              "session":{"index":0,"count":1,"clockRunning":false},"myWireId":1,"role":"FactionLeader","revoked":false,
              "revokedAt":null,"myCallsign":"BARON","memberCount":1,"onMapCount":0,"phoneSetUp":false,"center":null,
              "hasBoundary":false,"leaderCallsign":"BARON","ownerIsMe":true}]
            """);
        _f.TrackingApi.On($"GET events/{OwnedGameId}/roster", 200, "[]");
        _f.TrackingApi.On($"GET events/{OwnedGameId}/units", 200, "[]");   // the merge preview reads units too (#1287)
        (Person owner, Guid planId) = await _f.NewPlanAsync(confirmOwner: true);

        Guid sectionId = (await (await owner.Client.PostAsJsonAsync($"api/plans/{planId}/info-sections",
            new { title = "Briefing", bodyMarkdown = "Hold the ridge." })).Content
            .ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        // Published, because a player reads only PUBLISHED sections (B01) and the matrix expects a player
        // to reach this section's attachment routes.
        (await owner.Client.PostAsync($"api/plans/{planId}/info-sections/{sectionId}/publish", null)).EnsureSuccessStatusCode();

        Guid mapId = (await (await owner.Client.PostAsJsonAsync($"api/plans/{planId}/map-resources/external",
            new { externalUrl = "https://example.invalid/map", instructions = "North is up", friendlyName = "Ridge" }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        Guid platoonId = (await (await owner.Client.PostAsJsonAsync($"api/plans/{planId}/platoons",
            new { name = "1st Platoon", isCommandElement = false })).Content
            .ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        Guid squadId = (await (await owner.Client.PostAsJsonAsync($"api/plans/{planId}/platoons/{platoonId}/squads",
            new { name = "Alpha" })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        (Person player, Guid rowId) = await _f.NewPlayerAsync(planId, name: "Rostered");

        // A second co-leader, so removal and ownership routes have a real target that is not the owner.
        Person coLeader = await _f.NewCoLeaderAsync(planId);

        // A change request, submitted by the player the way a player submits one.
        Guid changeRequestId = (await (await player.Client.PostAsJsonAsync(
            $"api/plans/{planId}/change-requests", new { note = "Please move me to Alpha." }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // An attachment row: there is no endpoint that creates one without an upload, so it goes in
        // directly, the same way the file tests seed theirs.
        Guid attachmentId = await _f.DbAsync(async db =>
        {
            var a = new InfoSectionAttachment
            {
                Id = Guid.NewGuid(), InfoSectionId = sectionId, FriendlyName = "map.pdf",
                R2Key = $"plans/{planId}/sections/{sectionId}/map.pdf", ContentType = "application/pdf",
                FileSizeBytes = 1024,
            };
            db.InfoSectionAttachments.Add(a);
            await db.SaveChangesAsync();
            return a.Id;
        });

        // A sent announcement. Straight in, so seeding the matrix queues no email.
        Guid blastId = await _f.DbAsync(async db =>
        {
            var b = new NotificationBlast { Id = Guid.NewGuid(), FactionPlanId = planId, Subject = "Seed", Body = "Seed", SentAt = DateTime.UtcNow };
            db.NotificationBlasts.Add(b);
            await db.SaveChangesAsync();
            return b.Id;
        });

        // A radio net, straight in, for the {netId} routes (#1032).
        Guid netId = await _f.DbAsync(async db =>
        {
            var n = new RadioNet { FactionPlanId = planId, Name = "Seed", PrimaryChannel = "FRS1", CreatedAt = DateTimeOffset.UtcNow };
            db.RadioNets.Add(n);
            await db.SaveChangesAsync();
            return n.Id;
        });

        // One of each map feature, straight in (#1028). Routes and points are addressed by wire id 1.
        const string square = "{\"type\":\"Polygon\",\"coordinates\":[[[-97.8,30.2],[-97.7,30.2],[-97.7,30.3],[-97.8,30.2]]]}";
        (Guid zoneId, Guid structureId, Guid streetId) = await _f.DbAsync(async db =>
        {
            var z = new MapZone { FactionPlanId = planId, Type = ZoneType.Spawn, PolygonJson = square, CreatedAt = DateTimeOffset.UtcNow };
            var st = new MapStructure { FactionPlanId = planId, Number = 1, LatE7 = 302_000_000, LonE7 = -977_000_000, CreatedAt = DateTimeOffset.UtcNow };
            var sl = new MapStreetLabel { FactionPlanId = planId, Name = "Ranch Rd", GeometryJson = "{\"type\":\"LineString\",\"coordinates\":[[-97.8,30.2],[-97.7,30.2]]}", CreatedAt = DateTimeOffset.UtcNow };
            db.MapZones.Add(z);
            db.MapStructures.Add(st);
            db.MapStreetLabels.Add(sl);
            db.MapRoutes.Add(new MapRoute { FactionPlanId = planId, WireId = 1, Label = "Axis", CreatedAt = DateTimeOffset.UtcNow,
                Points = [new MapRoutePoint { Ordinal = 0, LatE7 = 302_000_000, LonE7 = -977_000_000 }, new MapRoutePoint { Ordinal = 1, LatE7 = 302_100_000, LonE7 = -977_100_000 }] });
            db.MapPois.Add(new MapPoi { FactionPlanId = planId, WireId = 1, Icon = IconType.Rally, LatE7 = 302_000_000, LonE7 = -977_000_000, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            return (z.Id, st.Id, sl.Id);
        });

        /* A trace layer waiting for pins (#1029), with its page image on disk, so the image and pins
         * routes answer the owner for real. 1000 x 1000 pixels; the pins below fit it. */
        await _f.DbAsync(async db =>
        {
            var t = new MapTraceLayer { FactionPlanId = planId, FileName = "field-map.png", ContentType = "image/png", SizeBytes = 1,
                SourceFolder = Guid.NewGuid(), ImageFolder = Guid.NewGuid(), ImageWidth = 1000, ImageHeight = 1000,
                Status = TraceStatus.NeedsPins, Version = 1, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
            db.MapTraceLayers.Add(t);
            await db.SaveChangesAsync();
            await _f.Services.GetRequiredService<MilsimPlanning.Api.Files.LocalFileService>().SaveAsync(
                MilsimPlanning.Api.Files.LocalFileService.Key(planId, t.Id, t.ImageFolder.Value, "page.jpg"), new MemoryStream([0xFF, 0xD8, 0xFF]), default);
            return 0;
        });

        // A second plan the owner leads, for the copy-from route (#1039).
        Guid copySourceId = (await (await owner.Client.PostAsJsonAsync("api/plans",
            new { eventName = "OP: IRON RIDGE", sideName = "Task Force Raven" })).Content
            .ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        return new Seed(planId, owner, sectionId, attachmentId, mapId, changeRequestId,
                        platoonId, squadId, rowId, player, coLeader.Id, blastId, netId, copySourceId, zoneId, structureId, streetId);
    }

    /// <summary>
    /// A valid body for every mutating route. The guard below FAILS when a route has no entry, so a
    /// new endpoint cannot slip through the matrix untested by being quietly skipped.
    /// </summary>
    private static Dictionary<string, Func<Seed, object?>> Bodies() => new(StringComparer.Ordinal)
    {
        ["PUT api/plans/{planId:guid}"] = _ => new { eventName = "OP: KESTREL RIDGE II", sideName = "Task Force Raven" },
        ["POST api/plans/{planId:guid}/copy"] = _ => new { copyInfoSectionIds = Array.Empty<Guid>() },
        // The side's map (#1028): valid bodies, so a 400 cannot pass as a refusal.
        ["PUT api/plans/{planId:guid}/map/boundary"] = _ => new { type = "Polygon", coordinates = new[] { new[] { new[] { -97.8, 30.2 }, new[] { -97.7, 30.2 }, new[] { -97.7, 30.3 }, new[] { -97.8, 30.2 } } } },
        ["PUT api/plans/{planId:guid}/map/grid"] = _ => new { mode = "Military", cellMeters = 100 },
        ["PUT api/plans/{planId:guid}/map/basemap"] = _ => new { tileUrl = "https://tiles.example.invalid/{z}/{x}/{y}.png", attested = true },
        ["PUT api/plans/{planId:guid}/map/pack-range"] = _ => new { minZoom = 13, maxZoom = 16 },
        ["POST api/plans/{planId:guid}/map/tile-test"] = _ => new { },
        ["POST api/plans/{planId:guid}/map/routes"] = _ => new { label = "Axis 2", color = 0xff0000, points = new[] { new { latE7 = 302_000_000, lonE7 = -977_000_000 }, new { latE7 = 302_100_000, lonE7 = -977_100_000 } } },
        ["PUT api/plans/{planId:guid}/map/routes/{wireId:long}"] = _ => new { label = "Axis renamed" },
        ["DELETE api/plans/{planId:guid}/map/routes/{wireId:long}"] = _ => null,
        ["POST api/plans/{planId:guid}/map/zones"] = _ => new { type = "Staging", polygon = new { type = "Polygon", coordinates = new[] { new[] { new[] { -97.8, 30.2 }, new[] { -97.7, 30.2 }, new[] { -97.7, 30.3 }, new[] { -97.8, 30.2 } } } } },
        ["PATCH api/plans/{planId:guid}/map/zones/{zoneId:guid}"] = _ => new { label = "Spawn" },
        ["DELETE api/plans/{planId:guid}/map/zones/{zoneId:guid}"] = _ => null,
        ["POST api/plans/{planId:guid}/map/structures"] = _ => new { latE7 = 302_000_000, lonE7 = -977_000_000 },
        ["PATCH api/plans/{planId:guid}/map/structures/{structureId:guid}"] = _ => new { label = "Barn" },
        ["DELETE api/plans/{planId:guid}/map/structures/{structureId:guid}"] = _ => null,
        ["POST api/plans/{planId:guid}/map/streets"] = _ => new { name = "Mill Rd", geometry = new { type = "LineString", coordinates = new[] { new[] { -97.8, 30.2 }, new[] { -97.7, 30.2 } } } },
        ["PATCH api/plans/{planId:guid}/map/streets/{streetId:guid}"] = _ => new { name = "Mill Road" },
        ["DELETE api/plans/{planId:guid}/map/streets/{streetId:guid}"] = _ => null,
        ["POST api/plans/{planId:guid}/map/pois"] = _ => new { icon = "Rally", color = 0x22c55e, latE7 = 302_000_000, lonE7 = -977_000_000, radiusM = 0 },
        ["PATCH api/plans/{planId:guid}/map/pois/{wireId:long}"] = _ => new { name = "Water point" },
        ["DELETE api/plans/{planId:guid}/map/pois/{wireId:long}"] = _ => null,
        /* The trace layer (#1029). The upload is multipart; as for the import preview, the matrix
         * asks whether the wrong caller is refused, and the service checks access before it reads
         * the body. The pins fit the seeded 1000 x 1000 page. */
        ["POST api/plans/{planId:guid}/map/trace"] = _ => new { },
        ["PUT api/plans/{planId:guid}/map/trace/pins"] = _ => new { pins = new[] {
            new { x = 0.0, y = 0.0, latE7 = 302_600_000, lonE7 = -977_600_000 },
            new { x = 1000.0, y = 0.0, latE7 = 302_600_000, lonE7 = -977_400_000 },
            new { x = 0.0, y = 1000.0, latE7 = 302_400_000, lonE7 = -977_600_000 } } },
        ["PUT api/plans/{planId:guid}/map/trace/opacity"] = _ => new { opacityPct = 40 },
        ["DELETE api/plans/{planId:guid}/map/trace"] = _ => null,
        /* The sender's Tracking token (#1049). No body: the plan is the route and the sender is the
         * caller. A stranger and a player are refused before any call to Tracking is made. */
        /* Start a send (#1051). A stranger and a player are refused before anything else is asked, and
         * Send:Enabled is off in this host, so even the owner cannot reach Tracking from here. */
        /* The Danger zone (#1068). Only a refusal is checked for these two: the owner's own withdraw and delete
         * have their own tests (WithdrawTests), because running them here would end or remove the seeded plan. */
        ["POST api/plans/{planId:guid}/withdraw"] = _ => new { confirmName = "Task Force Raven" },
        ["DELETE api/plans/{planId:guid}"] = _ => null,
        // Keep an ended plan (#1128). No body. The owner's own Keep has its test in PlanRetentionTests.
        ["POST api/plans/{planId:guid}/keep"] = _ => null,
        ["POST api/plans/{planId:guid}/send"] = _ => new { },
        ["POST api/plans/{planId:guid}/send/retry"] = _ => null,
        // G06 (#1065): an empty pick is a valid body; the access check runs before the "nothing ticked" answer.
        ["POST api/plans/{planId:guid}/send/update"] = _ => new { keys = Array.Empty<string>(), choices = new Dictionary<string, string>() },
        ["DELETE api/plans/{planId:guid}/send/update"] = _ => null,
        // Scheduled sends (#1054): a valid body, so a 400 for a bad time cannot pass as a refusal.
        ["PUT api/plans/{planId:guid}/send/schedule"] = _ => new { when = "evening" },
        ["DELETE api/plans/{planId:guid}/send/schedule"] = _ => null,
        ["POST api/plans/{planId:guid}/send/schedule/send-now"] = _ => null,
        ["POST api/plans/{planId:guid}/send/schedule/confirm-sender"] = _ => null,
        ["POST api/plans/{planId:guid}/send/emails/{playerId:guid}/resend"] = _ => null,
        // Who runs Tracking (#1207): a valid setting, and a real player id would 404 for the wrong reason, so the mark takes a seeded one.
        ["PUT api/plans/{planId:guid}/send/tracking-runners"] = _ => new { setting = "onePerSquad" },
        ["PUT api/plans/{planId:guid}/send/trackers/{playerId:guid}"] = _ => new { isTracker = true },
        ["POST api/plans/{planId:guid}/send/token"] = _ => null,
        ["DELETE api/plans/{planId:guid}/send/token"] = _ => null,
        // C06 (#1039): from the owner's other plan, briefing only (the seed plan already has units).
        ["POST api/plans/{planId:guid}/copy-from"] = s => new { sourcePlanId = s.CopySourceId, units = false, briefing = true, radioNets = false },
        // Radio nets (#1032): legal channels, so a 400 cannot pass as a refusal.
        ["POST api/plans/{planId:guid}/radio/nets"] = _ => new { name = "Matrix", primaryChannel = "FRS9" },
        ["PUT api/plans/{planId:guid}/radio/nets/{netId:guid}"] = _ => new { name = "Seed", primaryChannel = "FRS10" },
        ["PUT api/plans/{planId:guid}/radio/settings"] = _ => new { region = "US" },
        ["POST api/plans/{planId:guid}/announcements"] = _ => new { subject = "Stand to", body = "Brief at 0600." },
        ["POST api/plans/{planId:guid}/info-sections"] = _ => new { title = "Orders", bodyMarkdown = "Move out." },
        ["PUT api/plans/{planId:guid}/info-sections/{sectionId:guid}"] = _ => new { title = "Orders", bodyMarkdown = "Hold." },
        ["DELETE api/plans/{planId:guid}/info-sections/{sectionId:guid}"] = _ => null,
        // B01 (#1023). None takes a body: the section is the route and the caller is the editor.
        ["POST api/plans/{planId:guid}/info-sections/outline"] = _ => null,
        ["POST api/plans/{planId:guid}/info-sections/visit"] = _ => null,
        ["POST api/plans/{planId:guid}/info-sections/{sectionId:guid}/publish"] = _ => null,
        ["POST api/plans/{planId:guid}/info-sections/{sectionId:guid}/lock"] = _ => null,
        ["DELETE api/plans/{planId:guid}/info-sections/{sectionId:guid}/lock"] = _ => null,
        ["DELETE api/plans/{planId:guid}/info-sections/{sectionId:guid}/attachments/{attachmentId:guid}"] = _ => null,
        ["PATCH api/plans/{planId:guid}/info-sections/reorder"] = s => new { orderedIds = new[] { s.SectionId } },
        ["POST api/plans/{planId:guid}/info-sections/{sectionId:guid}/attachments/upload-url"] = _ =>
            new { fileName = "map.pdf", contentType = "application/pdf", fileSizeBytes = 1024 },
        ["POST api/plans/{planId:guid}/info-sections/{sectionId:guid}/attachments/confirm"] = s =>
            new { r2Key = $"plans/{s.PlanId}/sections/{s.SectionId}/map.pdf", friendlyName = "map.pdf",
                  contentType = "application/pdf", fileSizeBytes = 1024 },
        ["POST api/plans/{planId:guid}/map-resources/external"] = _ =>
            new { externalUrl = "https://example.invalid/m", instructions = "N up", friendlyName = "M" },
        ["POST api/plans/{planId:guid}/map-resources/{id:guid}/upload-url"] = _ =>
            new { fileName = "m.pdf", contentType = "application/pdf", fileSizeBytes = 1024,
                  friendlyName = "M", instructions = "N up" },
        ["POST api/plans/{planId:guid}/map-resources/{id:guid}/confirm"] = s =>
            new { r2Key = $"plans/{s.PlanId}/maps/{s.MapId}/m.pdf", contentType = "application/pdf", fileSizeBytes = 1024 },
        ["DELETE api/plans/{planId:guid}/map-resources/{id:guid}"] = _ => null,
        // MP1 (#1248): staff only. A player who could flip it would open a leaders-only link to the side.
        ["PUT api/plans/{planId:guid}/map-resources/{id:guid}/audience"] = _ => new { leadersOnly = true },
        ["POST api/plans/{planId:guid}/platoons"] = _ => new { name = "2nd Platoon", isCommandElement = false },
        ["PUT api/plans/{planId:guid}/platoons/{platoonId:guid}"] = _ => new { name = "Renamed Platoon" },
        ["DELETE api/plans/{planId:guid}/platoons/{platoonId:guid}"] = _ => null,
        ["POST api/plans/{planId:guid}/platoons/{platoonId:guid}/squads"] = _ => new { name = "Bravo" },
        ["PUT api/plans/{planId:guid}/squads/{squadId:guid}"] = _ => new { name = "Renamed Squad" },
        ["DELETE api/plans/{planId:guid}/squads/{squadId:guid}"] = _ => null,
        ["PUT api/plans/{planId:guid}/players/{playerId:guid}/platoon"] = s => new { platoonId = s.PlatoonId },
        ["PUT api/plans/{planId:guid}/players/{playerId:guid}/squad"] = s => new { squadId = s.SquadId },
        ["PATCH api/plans/{planId:guid}/players/{playerId:guid}/role"] = _ => new { role = "SquadLeader" },
        ["PATCH api/plans/{planId:guid}/players/{playerId:guid}/unit-role"] = _ => new { unitRole = "player" },
        ["POST api/plans/{planId:guid}/players/bulk-assign"] = s =>
            new { playerIds = new[] { s.PlayerRowId }, destination = s.SquadId.ToString() },
        ["POST api/plans/{planId:guid}/change-requests"] = _ => new { note = "Please move me." },
        ["POST api/plans/{planId:guid}/change-requests/{id:guid}/approve"] = s =>
            new { platoonId = s.PlatoonId, squadId = s.SquadId, commanderNote = "Approved." },
        ["POST api/plans/{planId:guid}/change-requests/{id:guid}/deny"] = _ => new { commanderNote = "Not this time." },
        ["DELETE api/plans/{planId:guid}/change-requests/{id:guid}"] = _ => null,
        ["POST api/plans/{planId:guid}/change-decisions"] = s =>
            new { eventPlayerId = s.PlayerRowId, decision = "approve", requestedChangeSummary = "move", commanderNote = "ok" },
        ["POST api/plans/{planId:guid}/roster/validate"] = _ => new { },
        ["POST api/plans/{planId:guid}/roster/commit"] = _ => new { },
        // The import preview (#1000). The file route takes multipart, like the roster ones above:
        // an empty body is enough here, because this matrix asks whether the WRONG role is refused,
        // and a refusal must happen before the body is read.
        ["POST api/plans/{planId:guid}/import/preview"] = _ => new { },
        ["POST api/plans/{planId:guid}/import/preview-text"] = _ => new { text = "Dana Ruiz dana@example.com" },

        /* Co-leaders (#1010). The accountId routes use a REAL staff id, seeded below, so an owner
         * gets a real answer rather than a 404 that would read as a refusal for everybody. */
        ["POST api/plans/{planId:guid}/staff/invites"] = _ => new { email = "invitee@example.com" },
        ["DELETE api/plans/{planId:guid}/staff/invites/{inviteId:guid}"] = _ => null,
        ["DELETE api/plans/{planId:guid}/staff/{accountId:guid}"] = _ => null,
        ["POST api/plans/{planId:guid}/staff/{accountId:guid}/ownership"] = _ => null,

        /* Taking a side over (#1011). None takes a body: who is asking is the caller, and the
         * side is the route. */
        ["POST api/plans/{planId:guid}/staff/takeover"] = _ => null,
        ["POST api/plans/{planId:guid}/staff/takeover/decline"] = _ => null,
        ["DELETE api/plans/{planId:guid}/staff/takeover"] = _ => null,
        // Recruiting (#1003). The link routes take no body; the settings route takes the two switches.
        ["POST api/plans/{planId:guid}/recruiting/link"] = _ => null,
        ["DELETE api/plans/{planId:guid}/recruiting/link"] = _ => null,
        ["POST api/plans/{planId:guid}/give-up-place"] = _ => null,
        ["DELETE api/plans/{planId:guid}/radio/nets/{netId:guid}"] = _ => null,
        ["PATCH api/plans/{planId:guid}/recruiting/settings"] = _ => new { cap = 200 },
        ["POST api/plans/{planId:guid}/recruiting/approvals/{rowId:guid}"] = _ => null,
        ["DELETE api/plans/{planId:guid}/recruiting/approvals/{rowId:guid}"] = _ => null,

        // "Not him" on C03b (#1002). No body: the place is the route and the caller is the leader.
        ["DELETE api/plans/{planId:guid}/recruiting/places/{placeId:guid}/claim"] = _ => null,
        // A new claim link for one open place (#1228). No body.
        ["POST api/plans/{planId:guid}/recruiting/places/{placeId:guid}/link"] = _ => null,

        /* Not a staff route: the caller is somebody who was offered a place. A stranger gets 404,
         * the same as every other plan route, so the matrix can check it the same way. */
        ["POST api/join/offers/{planId:guid}/accept"] = _ => null,

        /* Saying no to an offer, or leaving the waitlist (#1006). Same shape as accept: the
         * caller is a person who was offered a place or is waiting for one, not staff. */
        ["POST api/join/offers/{planId:guid}/leave"] = _ => null,

        /* A commit takes a preview back. The shape matters more than the content here: the matrix
         * asks whether the route REFUSES the wrong caller, and a body the model binder rejects
         * would answer 400 for everyone and look like a refusal. */
        ["POST api/plans/{planId:guid}/import/commit"] = _ => new
        {
            sourceKind = 1,
            columns = Array.Empty<object>(),
            players = Array.Empty<object>(),
            issues = Array.Empty<object>(),
            summary = new
            {
                newPlayers = 0, updatesAndMergedRepeats = 0, callsignsToFix = 0, errors = 0,
                sourceRowCount = 0, afterSideFilter = 0, withEmail = 0, placesToClaim = 0,
            },
        },
        ["PUT api/plans/{planId:guid}/files/{resourceId:guid}/{uploadId:guid}/{fileName}"] = _ => new { },
    };

    /// <summary>
    /// The routes a rostered member with no staff role may legitimately reach. Short, and checked in
    /// BOTH directions by <see cref="A_rostered_member_reaches_only_the_routes_meant_for_them"/>:
    /// everything here must actually work for a player, and everything else must refuse. Listing a
    /// route here that really refuses fails the test, so the list cannot quietly grow.
    /// </summary>
    private static readonly HashSet<string> PlayerMay = new(StringComparer.Ordinal)
    {
        "GET api/plans/{planId:guid}",
        // NOT the overview (E01/E02, #1009): it is for unit leaders and up, because it carries staff
        // activity and addresses. A plain player must be refused there, and this list proves it.
        /* The shell's own view (#1245), NOT the overview above. It has the same shape but carries no counts,
         * activity, readiness rows, email or join link, so every member of the side may read it. Without it
         * the workspace shell cannot load for a player. OverviewTests checks what it leaves out. */
        "GET api/plans/{planId:guid}/overview/player",
        "GET api/plans/{planId:guid}/announcements",
        "GET api/plans/{planId:guid}/info-sections",
        // B02 (#1024): a reader's own "last opened" row. It is theirs by account id, not by a route id.
        "GET api/plans/{planId:guid}/info-sections/visit",
        "POST api/plans/{planId:guid}/info-sections/visit",
        "GET api/plans/{planId:guid}/map-resources",
        /* MP3 (#1030): the player map view. PlayerMapTests checks that the audience filter keeps
         * leaders-only and other units' items away from a plain player. */
        "GET api/plans/{planId:guid}/map/player",
        "GET api/plans/{planId:guid}/my-assignment",
        /* The player home (#1037): the caller's own row only. Giving up the place is the player's
         * own act; it sorts after every other route a player may reach, so the walk is not cut short. */
        "GET api/plans/{planId:guid}/my-home",
        "POST api/plans/{planId:guid}/give-up-place",
        "GET api/plans/{planId:guid}/units",

        /* CM2 (#1032): "players see their own nets". The service filters the nets to the side's
         * and the player's own unit's, and RadioNetTests checks what each reader gets. */
        "GET api/plans/{planId:guid}/radio",
        "GET api/plans/{planId:guid}/radio/chirp.csv",

        /* S03's table: a player may "view roster" (#1007). The list itself is theirs to read; the
         * ADDRESSES are not, and RosterListTests covers that. The CSV export is staff only and
         * stays out of this list. */
        "GET api/plans/{planId:guid}/roster",
        "GET api/plans/{planId:guid}/change-requests/mine",
        "POST api/plans/{planId:guid}/change-requests",

        /* Taking a place that was offered after a waitlist (#1003). This one is FOR a player: the
         * caller is on the roster and a place is being held for them, so staff access would be the
         * wrong rule. Somebody with no offer gets 409, and somebody not on the plan at all gets
         * 404, identical to a plan that does not exist. */
        "POST api/join/offers/{planId:guid}/accept",

        /* "No thanks", and "Leave the waitlist" (#1006). FOR a player, like accept: a person
         * telling the side they are not coming. Somebody on the side is refused with 409, which
         * LeaveAsync holds on purpose, because losing your place by mis-tapping is a different
         * and much worse screen. */
        "POST api/join/offers/{planId:guid}/leave",

        /* Found by the matrix rather than assumed, and each one is a real player permission backed
         * by RequireAsync(planId, PlanRole.Player) in the service:
         *   - a player withdraws their OWN change request (RosterChangeRequestService);
         *   - a player reads a briefing attachment, both the link and the file (ContentService).
         * I had left all three off the list and the test said so, which is the half of this check
         * that stops the allow-list being a guess. */
        "DELETE api/plans/{planId:guid}/change-requests/{id:guid}",
        "GET api/plans/{planId:guid}/info-sections/{sectionId:guid}/attachments/{attachmentId:guid}/download-url",
        "GET api/plans/{planId:guid}/info-sections/{sectionId:guid}/attachments/{attachmentId:guid}/file",
    };

    private static string Url(Route r, Seed s)
    {
        string url = r.Template;
        url = Replace(url, "planId", s.PlanId);
        url = Replace(url, "sectionId", s.SectionId);
        url = Replace(url, "attachmentId", s.AttachmentId);
        url = Replace(url, "platoonId", s.PlatoonId);
        url = Replace(url, "squadId", s.SquadId);
        url = Replace(url, "playerId", s.PlayerRowId);
        /* A co-leader that really is on this plan. A random id would make the owner's own call a
         * 404 as well, and "404 for everybody" reads as a refusal while proving nothing. */
        url = Replace(url, "accountId", s.CoLeaderAccountId);
        /* A REAL roster row. With a random id the owner also gets 404, and "404 for everybody"
         * reads as a refusal while proving nothing about the caller's role. */
        url = Replace(url, "placeId", s.PlayerRowId);
        /* A REAL row id, not a random one. With a random id the owner also gets 404, and "404 for
         * everybody" reads as a refusal while proving nothing about the caller's role (#1003). */
        url = Replace(url, "rowId", s.PlayerRowId);
        url = Replace(url, "blastId", s.BlastId);
        url = Replace(url, "netId", s.NetId);
        url = Replace(url, "gameId", OwnedGameId);
        url = Replace(url, "zoneId", s.MapZoneId);
        url = Replace(url, "structureId", s.MapStructureId);
        url = Replace(url, "streetId", s.MapStreetId);
        url = Regex.Replace(url, @"\{wireId(:[^}]*)?\}", "1");
        url = Replace(url, "resourceId", s.MapId);
        url = Replace(url, "uploadId", Guid.NewGuid());
        // `{id:guid}` means whatever the controller's own resource is: a map under map-resources,
        // a change request under change-requests.
        if (url.Contains("map-resources/{id")) url = Replace(url, "id", s.MapId);
        if (url.Contains("change-requests/{id")) url = Replace(url, "id", s.ChangeRequestId);
        // A trace tile (#1029): a real tile address; the seeded layer has no tiles, so the owner gets 204.
        url = Regex.Replace(url, @"\{(z|x|y)(:[^}]*)?\}", "1");
        url = Regex.Replace(url, @"\{[^}]*:guid[^}]*\}", Guid.NewGuid().ToString());
        url = Regex.Replace(url, @"\{[^}]*\}", "file.pdf");
        return url.TrimStart('/');
    }

    private static string Replace(string url, string name, Guid value) =>
        Regex.Replace(url, @"\{" + name + @"(:[^}]*)?\}", value.ToString(), RegexOptions.IgnoreCase);

    private async Task<HttpResponseMessage> CallAsync(HttpClient c, Route r, Seed s, Dictionary<string, Func<Seed, object?>> bodies)
    {
        string url = Url(r, s);
        HttpContent? content = null;
        if (r.Mutates && bodies.TryGetValue(r.Key, out var make))
        {
            object? body = make(s);
            if (body is not null) content = JsonContent.Create(body);
        }
        return r.Verb switch
        {
            "GET" => await c.GetAsync(url),
            "DELETE" => await c.DeleteAsync(url),
            "POST" => await c.PostAsync(url, content ?? JsonContent.Create(new { })),
            "PUT" => await c.PutAsync(url, content ?? JsonContent.Create(new { })),
            "PATCH" => await c.PatchAsync(url, content ?? JsonContent.Create(new { })),
            _ => await c.SendAsync(new HttpRequestMessage(new HttpMethod(r.Verb), url) { Content = content }),
        };
    }

    /// <summary>
    /// Refused means the access check turned the caller away: 404 (the plan is not acknowledged) or
    /// 403. A 400 is NOT a refusal — it means the request reached validation, which is past the
    /// point where a stranger should have been stopped.
    /// </summary>
    private static bool Refused(HttpResponseMessage r) =>
        r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden;

    [Fact]
    public void Every_mutating_route_has_a_body_and_the_list_covers_every_area()
    {
        List<Route> routes = PlanRoutes();
        var bodies = Bodies();

        routes.Should().HaveCountGreaterThanOrEqualTo(35,
            "a much smaller number means the enumeration broke, and every refusal test in this " +
            "file would then pass while testing nothing");

        // The guard Wolf asked for: a new mutating endpoint must be given a real body here, or this
        // fails by name. Without it a route could be added and silently sent {} forever, which is
        // how 400s started counting as refusals in the first place.
        var missing = routes.Where(r => r.Mutates && !bodies.ContainsKey(r.Key)).Select(r => r.Key).ToList();
        missing.Should().BeEmpty("every mutating plan route needs a valid sample body in Bodies(): "
                                 + string.Join("; ", missing));

        var stale = bodies.Keys.Where(k => routes.All(r => r.Key != k)).ToList();
        stale.Should().BeEmpty("Bodies() lists routes that no longer exist: " + string.Join("; ", stale));

        foreach (string area in new[]
                 { "roster", "import", "units", "info-sections", "map-resources", "announcements", "files", "change-requests" })
            routes.Should().Contain(r => r.Template.Contains(area, StringComparison.OrdinalIgnoreCase),
                $"plan routes under {area} must be in the matrix");
    }

    [Fact]
    public async Task A_stranger_is_refused_on_every_plan_route()
    {
        Seed s = await SeedAsync();
        Person stranger = await _f.PersonAsync();
        var bodies = Bodies();
        List<Route> routes = PlanRoutes();

        var wrong = new List<string>();
        foreach (Route r in routes)
        {
            HttpResponseMessage res = await CallAsync(stranger.Client, r, s, bodies);
            if (!Refused(res)) wrong.Add($"{r} -> {(int)res.StatusCode}");
        }

        wrong.Should().BeEmpty(
            "a stranger has no role on this plan, so every route must answer 403 or 404 — a 2xx is a " +
            "hole and a 400 means the request reached validation instead of being turned away: "
            + string.Join("; ", wrong));
    }

    [Fact]
    public async Task A_rostered_member_reaches_only_the_routes_meant_for_them()
    {
        Seed s = await SeedAsync();
        var bodies = Bodies();
        List<Route> routes = PlanRoutes();

        var gotInWhereTheyShouldNot = new List<string>();
        var refusedWhereTheyShould = new List<string>();

        foreach (Route r in routes)
        {
            HttpResponseMessage res = await CallAsync(s.Player.Client, r, s, bodies);
            bool allowed = PlayerMay.Contains(r.Key);

            if (!allowed && !Refused(res)) gotInWhereTheyShouldNot.Add($"{r} -> {(int)res.StatusCode}");
            if (allowed && Refused(res)) refusedWhereTheyShould.Add($"{r} -> {(int)res.StatusCode}");
        }

        gotInWhereTheyShouldNot.Should().BeEmpty(
            "a rostered member is not staff and must be refused everywhere outside PlayerMay: "
            + string.Join("; ", gotInWhereTheyShouldNot));

        // The other direction, so the allow-list cannot quietly grow: everything on it must really work.
        refusedWhereTheyShould.Should().BeEmpty(
            "PlayerMay lists routes a player cannot actually reach, so the list is wrong: "
            + string.Join("; ", refusedWhereTheyShould));
    }

    [Fact]
    public async Task An_owner_succeeds_where_the_stranger_was_refused()
    {
        Seed s = await SeedAsync();
        Person stranger = await _f.PersonAsync();
        var bodies = Bodies();

        List<Route> reads = PlanRoutes()
            .Where(r => r.Verb == "GET" && !r.Template.Contains("/my-", StringComparison.OrdinalIgnoreCase)
                        && !r.Template.Contains("/file", StringComparison.OrdinalIgnoreCase)
                        && !r.Template.Contains("download-url", StringComparison.OrdinalIgnoreCase))
            .ToList();
        reads.Should().NotBeEmpty();

        var ownerFailed = new List<string>();
        foreach (Route r in reads)
        {
            HttpResponseMessage asOwner = await CallAsync(s.Owner.Client, r, s, bodies);
            HttpResponseMessage asStranger = await CallAsync(stranger.Client, r, s, bodies);
            if (!asOwner.IsSuccessStatusCode) ownerFailed.Add($"{r} -> {(int)asOwner.StatusCode}");
            Refused(asStranger).Should().BeTrue($"{r} must refuse a stranger");
        }

        ownerFailed.Should().BeEmpty(
            "if the owner cannot read these either, the stranger's 404s prove nothing: "
            + string.Join("; ", ownerFailed));
    }

    /// <summary>
    /// The mutation control Wolf asked for. Without it, an app that refused every write to everybody
    /// would make the refusal tests above pass while the product did nothing at all.
    /// </summary>
    [Fact]
    public async Task A_co_leader_can_change_things()
    {
        /* A plain plan, not the full seed: this control only needs somebody staff and something to
         * change, and the seed builds a section, a map, a platoon, a squad, a player and a change
         * request that nothing here looks at. CI runs on a shared box, so a test that asks for rows
         * it never reads is load somebody else pays for. */
        (Person owner, Guid planId) = await _f.NewPlanAsync();
        Person coLeader = await _f.NewCoLeaderAsync(planId);
        Seed s = new(planId, owner, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty,
                     Guid.Empty, Guid.Empty, Guid.Empty, owner, coLeader.Id, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty);

        (await coLeader.Client.PutAsJsonAsync($"api/plans/{s.PlanId}",
            new { eventName = "OP: KESTREL RIDGE II", sideName = "Task Force Raven" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await coLeader.Client.PostAsJsonAsync($"api/plans/{s.PlanId}/info-sections",
            new { title = "Co-leader section", bodyMarkdown = "Written by a co-leader." }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        (await coLeader.Client.PostAsJsonAsync($"api/plans/{s.PlanId}/platoons",
            new { name = "3rd Platoon", isCommandElement = false }))
            .IsSuccessStatusCode.Should().BeTrue();

        (await coLeader.Client.GetAsync($"api/plans/{s.PlanId}/units")).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
