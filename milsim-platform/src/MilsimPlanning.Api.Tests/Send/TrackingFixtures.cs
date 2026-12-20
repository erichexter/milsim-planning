namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// What BLUFOR Tracking answers, one body for each call (#1048).
///
/// <para><b>WHERE THESE COME FROM.</b> They are written out by hand from the shapes in erichexter/airsoft-app
/// services/FieldCoord.Api at 10db35a (Program.cs <c>Shapes</c>, CommandEndpoints.cs, GameplanEndpoints.cs,
/// ZoneEndpoints.cs, AoConfigEndpoints.cs, JoinCodes.cs, ApiTokens.cs), field for field, with the real
/// camelCase names and enum strings. They were NOT recorded from a running Tracking: that needs its
/// database, and this repo's CI has none. If Tracking changes a shape, these do not notice; the fix is
/// to re-read the source and edit this file.</para>
///
/// <para>The briefing answers (T1) are the exception. Tracking master has no briefing route yet, so
/// those two bodies follow BUILD-PLAN section 4 and have no source to check against.</para>
/// </summary>
public static class TrackingFixtures
{
    public const string EventId = "7b1f6a52-4a9e-4d1d-9a3e-0c6f1f0a1001";
    public const string Session = """{"index":0,"count":1,"clockRunning":false}""";

    public const string Created = $$$"""
        {"id":"{{{EventId}}}","wireId":3,"name":"OP: KESTREL RIDGE","location":"Kestrel Ranch","startsAt":"2026-12-12T15:00:00+00:00",
         "state":"Scheduled","session":{{{Session}}},"memberCount":0,"myWireId":1,"myCallsign":"BARON","center":{"latE7":302500000,"lonE7":-977500000}}
        """;

    public const string Summary = $$$"""
        {"id":"{{{EventId}}}","wireId":3,"name":"OP: KESTREL RIDGE II","location":"Kestrel Ranch","startsAt":"2026-12-12T15:00:00+00:00",
         "state":"Scheduled","session":{{{Session}}},"memberCount":12}
        """;

    public const string Grid = """
        {"mode":"Military","cellMeters":100,"originLatE7":null,"originLonE7":null,"labelPlacement":"Cell","labelSize":"Medium",
         "lineWidthPx":2,"lineOpacityPct":55,"lineColor":"white"}
        """;

    public const string Polygon = """{"type":"Polygon","coordinates":[[[-97.753,30.247],[-97.744,30.2462],[-97.7448,30.253],[-97.753,30.247]]]}""";

    public const string AoConfig = $$$"""{"boundary":{{{Polygon}}},"grid":{{{Grid}}},"basemap":null}""";

    public const string AoConfigWithBasemap = $$$"""
        {"boundary":{{{Polygon}}},"grid":{{{Grid}}},"basemap":{"name":"Drone survey","tileUrl":"https://tiles.example.com/{z}/{x}/{y}.png",
         "attribution":"Raven","minZoom":13,"maxZoom":18,"attestedAt":"2026-12-07T01:00:00+00:00"}}
        """;

    public const string Member = """
        {"wireId":1,"email":"baron@example.com","emailHidden":false,"callsign":"BARON","unit":null,"kind":"Player","unitWireId":null,
         "role":"FactionLeader","platoonColor":null,"keyed":false,"revoked":false,"canSign":false,"signedUp":true,"checkedIn":false,
         "keyIssuedAt":null,"invitedAt":null}
        """;

    public const string Detail = $$$"""
        {"id":"{{{EventId}}}","wireId":3,"name":"OP: KESTREL RIDGE","location":"Kestrel Ranch","startsAt":"2026-12-12T15:00:00+00:00",
         "state":"Scheduled","session":{{{Session}}},"members":[{{{Member}}}],"boundary":{{{Polygon}}},"grid":{{{Grid}}},"basemap":null}
        """;

    public const string Mine = $$$"""
        [{"id":"{{{EventId}}}","wireId":3,"name":"OP: KESTREL RIDGE","location":"Kestrel Ranch","startsAt":"2026-12-12T15:00:00+00:00",
          "state":"Scheduled","session":{{{Session}}},"myWireId":1,"role":"FactionLeader","revoked":false,"revokedAt":null,
          "myCallsign":"BARON","memberCount":12,"onMapCount":0,"phoneSetUp":false,"center":{"latE7":302500000,"lonE7":-977500000},
          "hasBoundary":true,"leaderCallsign":"BARON","ownerIsMe":true},
         {"id":"2c1f6a52-4a9e-4d1d-9a3e-0c6f1f0a2002","wireId":2,"name":"Someone else's game","location":null,"startsAt":"2026-11-30T15:00:00+00:00",
          "state":"Ended","session":{{{Session}}},"myWireId":4,"role":"Soldier","revoked":false,"revokedAt":null,"myCallsign":"VIPER",
          "memberCount":40,"onMapCount":0,"phoneSetUp":true,"center":null,"hasBoundary":false,"leaderCallsign":"ATLAS","ownerIsMe":false}]
        """;

    public const string Unit = """{"wireId":1,"name":"1st Platoon","kind":"Platoon","parentUnitWireId":null}""";
    public const string UnitList = $"[{Unit},{{\"wireId\":2,\"name\":\"1-1 Viper\",\"kind\":\"Squad\",\"parentUnitWireId\":1}}]";

    public const string RosterResult = """
        {"added":2,"updated":1,"errors":[{"email":"bad@example.com","callsign":"x@y","issue":"callsign cannot contain '@'. Do not use your email: teammates see your callsign on the map."}],
         "total":4,"unitsCreated":2}
        """;

    public const string MemberList = $"[{Member}]";
    public const string Revoked = """{"wireId":4,"revokedAt":"2026-12-07T02:00:00+00:00","reason":"Left the side"}""";

    public const string Poi = """
        {"wireId":1,"icon":"Objective","color":12597547,"name":"CP1","affiliation":"Unknown","latE7":302515000,"lonE7":-977470000,"radiusM":0,
         "audience":{"scope":"Faction","unitWireId":null},"objective":true,"expireT":0,"retracted":false,"authorWireId":1,
         "createdAt":"2026-12-07T01:00:00+00:00"}
        """;
    public const string PoiList = $$$"""{"asMember":1,"pois":[{{{Poi}}}]}""";

    public const string Zone = $$$"""
        {"id":"9d1f6a52-4a9e-4d1d-9a3e-0c6f1f0a3003","type":"Spawn","polygon":{{{Polygon}}},"fillColorRgb":2278750,"fillOpacityPct":25,
         "label":"Raven spawn","createdAt":"2026-12-07T01:00:00+00:00"}
        """;
    public const string ZoneList = $$$"""{"zones":[{{{Zone}}}]}""";

    public const string Order = """
        {"wireId":1,"poiWireId":null,"text":"Download the event map before you drive out.","audience":{"scope":"Faction","unitWireId":null},
         "expireT":0,"retracted":false,"authorWireId":1,"createdAt":"2026-12-07T01:00:00+00:00","myAck":null}
        """;

    public const string JoinCode = """
        {"id":"5e1f6a52-4a9e-4d1d-9a3e-0c6f1f0a4004","code":"K7PQ-92XM","joinUrl":"https://blufor.hexception.com/airsoft-api/join?c=K7PQ-92XM",
         "expiresAt":"2026-12-13T15:00:00+00:00","maxUses":300,"role":"Soldier","unitId":null,"kind":"invite"}
        """;

    public const string Meta = """{"apiVersion":"1.0.3","features":["join.authenticated","joinCodes.kind","events.mine.details","me"]}""";
    public const string MetaWithRename = """{"apiVersion":"1.0.4","features":["joinCodes.kind","me","units.rename"]}""";
    public const string MetaWithMembersRole = """{"apiVersion":"1.0.5","features":["joinCodes.kind","me","members.role"]}""";
    public const string MetaWithBriefing = """{"apiVersion":"1.0.4","features":["joinCodes.kind","me","events.briefing"]}""";

    // POST /auth/tokens and GET /auth/tokens (ApiTokens.cs at 10db35a). The secret is in the create answer once.
    public const string ApiTokenSecret = "bft_0123456789abcdef0123456789abcdef";
    public const string ApiTokenId = "8a1f6a52-4a9e-4d1d-9a3e-0c6f1f0a6006";
    public const string ApiTokenMade = $$$"""
        {"id":"{{{ApiTokenId}}}","name":"BLUFOR Planning: Task Force Raven · OP: KESTREL RIDGE","scope":"write","hint":"cdef",
         "createdAt":"2026-12-07T01:00:00+00:00","token":"{{{ApiTokenSecret}}}"}
        """;
    public const string ApiTokenList = $$$"""
        [{"id":"{{{ApiTokenId}}}","name":"BLUFOR Planning: Task Force Raven · OP: KESTREL RIDGE","scope":"write","hint":"cdef",
          "createdAt":"2026-12-07T01:00:00+00:00","lastUsedAt":null,"revokedAt":null}]
        """;

    // T1 (BUILD-PLAN section 4). No Tracking source to check these against.
    public const string BriefingVersion = """{"version":1,"publishedAt":"2026-12-07T02:00:00+00:00"}""";
    public const string BriefingFile = """{"id":"6f1f6a52-4a9e-4d1d-9a3e-0c6f1f0a5005","name":"map.pdf","contentType":"application/pdf","sizeBytes":4,"sha256":"abc123"}""";
}
