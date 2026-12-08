using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using MilsimPlanning.Api.Tests.Send;
using Xunit;

namespace MilsimPlanning.TrackingContract.Tests;

/// <summary>Runs the scenario once against each server, and keeps both answers for every test below.</summary>
public sealed class Runs : IAsyncLifetime
{
    public RealTracking Server { get; } = new();
    public List<Seen> Real { get; private set; } = [];
    public List<Seen> Fake { get; private set; } = [];

    public async Task InitializeAsync()
    {
        await Server.StartAsync();
        (string email, string token) = await Server.SenderAsync();
        Real = await Scenario.RunAsync(Server.Server.CreateHandler(), token, email, real: true);

        var fake = new FakeTrackingApiServer { Game = new FakeTrackingGame { OwnerEmail = email } };
        // /meta is a fixture, not the fake game. Its lists come from the real answer, so only its SHAPE is under test.
        JsonElement meta = Real.Single(s => s.Name == "meta").Body!.Value;
        fake.On("GET meta", 200, meta.GetRawText());
        Fake = await Scenario.RunAsync(fake, "fake-token", email, real: false);
    }

    public Task DisposeAsync() => Server.StopAsync();
}

/// <summary>
/// #1306, M1c review M11. Planning's Tracking client against the real Tracking server (the airsoft-app
/// commit in <see cref="TrackingPin"/>), and the same calls against the fake the Send tests use.
///
/// <para>WHY. A fake that drifts from the real server hides integration bugs. The gate reviews found two.
/// Each test below fails for a different drift, and the README of this project says how each was shown red.</para>
/// </summary>
public class ContractTests(Runs runs) : IClassFixture<Runs>
{
    /// <summary>Every call the scenario makes. A guard: an empty scenario passes every check below.</summary>
    public static readonly string[] Calls =
    [
        "meta", "game create", "unit create platoon", "unit create squad", "roster send", "unit rename",
        "map boundary", "map grid", "map base layer", "roster read", "points send", "zones send", "first order",
        "walk-up join link", "move start", "read game after move", "read join codes after move", "read mine (G03)", "read game (G03)", "read roster (G05)", "read join codes (G05)",
        "read units (G06)", "read map (G03)", "read points (G03)", "read zones (G03)",
        "member revoke", "read roster after revoke", "member unrevoke", "member unrevoke again", "read roster after unrevoke",
        "field move", "read roster after field move", "role re-import", "read roster after role re-import",
        "end game", "read game after end",
    ];

    public static TheoryData<string> CallNames() { var d = new TheoryData<string>(); foreach (string c in Calls) d.Add(c); return d; }

    [Fact]
    public void The_checkout_is_the_pinned_commit()
    {
        string src = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../tracking-src"));
        string? env = Environment.GetEnvironmentVariable("TRACKING_SRC");
        string head = File.ReadAllText(Path.Combine(env ?? src, ".git/HEAD")).Trim();
        head.Should().Be(TrackingPin.Sha, "tracking-src must be the commit pinned in TrackingPin.cs; run tools/fetch-tracking.sh");
    }

    [Fact]
    public void The_scenario_made_every_call_on_both_servers()
    {
        runs.Real.Select(s => s.Name).Should().Equal(Calls);
        runs.Fake.Select(s => s.Name).Should().Equal(Calls);
    }

    [Theory, MemberData(nameof(CallNames))]
    public void The_real_server_accepts_the_call_and_sends_every_field_Planning_reads(string call)
    {
        Seen real = runs.Real.Single(s => s.Name == call);
        real.Status.Should().BeInRange(200, 299, $"{real.Route} must succeed");
        real.Body.Should().NotBeNull($"{real.Route} must answer a JSON body");
        Missing(real.Reads, real.Body!.Value, "$").Should().BeEmpty($"{real.Route}: Planning reads these fields and the real server did not send them");
    }

    [Theory, MemberData(nameof(CallNames))]
    public void The_fake_answers_with_the_same_shape_as_the_real_server(string call)
    {
        Seen real = runs.Real.Single(s => s.Name == call), fake = runs.Fake.Single(s => s.Name == call);
        fake.Route.Should().Be(real.Route);
        fake.Status.Should().Be(real.Status, "the fake and the real server must agree on the status of " + real.Route);
        Missing(fake.Reads, fake.Body!.Value, "$").Should().BeEmpty($"{fake.Route}: the fake leaves out fields Planning reads");

        var realShape = Shape(real.Body!.Value);
        var fakeShape = Shape(fake.Body!.Value);
        // The fake must not invent a field the real server does not send, and must not give a field a different kind.
        foreach ((string path, string kind) in fakeShape)
        {
            // A null in the fake where the real server sends an object (a game with no centre yet) is a nullable field, not a drift.
            if (kind == "null" && realShape.Keys.Any(k => k.StartsWith(path + ".", StringComparison.Ordinal) || k.StartsWith(path + "[]", StringComparison.Ordinal))) continue;
            realShape.Should().ContainKey(path, $"{fake.Route}: the fake sends '{path}', which the real server does not");
            if (kind != "null" && realShape[path] != "null") realShape[path].Should().Be(kind, $"{fake.Route}: '{path}' has another JSON type in the fake");
        }
        // And the reverse for the fields Planning reads: covered by the Missing() check on both sides above.
    }

    [Fact]
    public void Moving_the_start_moves_the_game_and_its_walk_up_code_on_both_servers()
    {
        foreach ((string who, List<Seen> run) in new[] { ("real", runs.Real), ("fake", runs.Fake) })
        {
            JsonElement moved = run.Single(s => s.Name == "move start").Body!.Value;
            moved.GetProperty("startsAt").GetDateTimeOffset().Should().Be(Scenario.MovedStart, $"{who}: the PUT answer carries the new start");
            run.Single(s => s.Name == "read game after move").Body!.Value.GetProperty("startsAt").GetDateTimeOffset()
                .Should().Be(Scenario.MovedStart, $"{who}: a read after the PUT shows the new start");
            JsonElement codes = run.Single(s => s.Name == "read join codes after move").Body!.Value;
            codes.GetArrayLength().Should().Be(1);
            codes[0].GetProperty("expiresAt").GetDateTimeOffset().Should().Be(Scenario.MovedStart.AddHours(24), $"{who}: the invite code runs to a day after the NEW start");
            codes[0].GetProperty("usable").GetBoolean().Should().BeTrue($"{who}: the moved code still works");
        }
    }

    [Fact]
    public void Ending_the_game_answers_Ended_and_the_read_agrees_on_both_servers()
    {
        foreach ((string who, List<Seen> run) in new[] { ("real", runs.Real), ("fake", runs.Fake) })
        {
            run.Single(s => s.Name == "end game").Body!.Value.GetProperty("state").GetString().Should().Be("Ended", $"{who}: the end answer");
            run.Single(s => s.Name == "read game after end").Body!.Value.GetProperty("state").GetString().Should().Be("Ended", $"{who}: a read after the end");
        }
    }

    // ── #1310: what the answers SAY, not only their shape ───────────────────

    public static TheoryData<bool> Servers() => new() { true, false };

    private List<Seen> On(bool real) => real ? runs.Real : runs.Fake;

    private JsonElement RosterMember(bool real, string call, string email) =>
        On(real).Single(s => s.Name == call).Body!.Value.EnumerateArray().Single(m => m.GetProperty("email").GetString() == email);

    [Theory, MemberData(nameof(Servers))]
    public void Revoke_marks_the_member_and_unrevoke_clears_it_and_a_second_unrevoke_is_not_an_error(bool real)
    {
        RosterMember(real, "read roster after revoke", "p2@example.com").GetProperty("revoked").GetBoolean().Should().BeTrue();
        RosterMember(real, "read roster after unrevoke", "p2@example.com").GetProperty("revoked").GetBoolean().Should().BeFalse();
        On(real).Single(s => s.Name == "member unrevoke again").Status.Should().Be(200);
        JsonElement r = On(real).Single(s => s.Name == "member revoke").Body!.Value;
        r.GetProperty("reason").GetString().Should().Be("Left the side");
        r.TryGetProperty("revokedAt", out _).Should().BeTrue();
    }

    [Theory, MemberData(nameof(Servers))]
    public void A_field_move_changes_the_unit_id_and_the_unit_text_follows_the_id(bool real)
    {
        // At the pinned commit the roster text is built from the unit record (airsoft-app #1287), so the text and the id agree.
        // The issue text says the text stays; it did before the pin. A fake that keeps the old text fails here.
        JsonElement before = RosterMember(real, "roster read", "p1@example.com");
        JsonElement after = RosterMember(real, "read roster after field move", "p1@example.com");
        uint platoonWire = On(real).Single(s => s.Name == "unit create platoon").Body!.Value.GetProperty("wireId").GetUInt32();
        before.GetProperty("unitWireId").GetUInt32().Should().NotBe(platoonWire, "the control: the player started in the squad");
        after.GetProperty("unitWireId").GetUInt32().Should().Be(platoonWire);
        after.GetProperty("unit").GetString().Should().Be("1st Platoon (Blue)", "the platoon was renamed, and the text is built from the unit record");
    }

    [Theory, MemberData(nameof(Servers))]
    public void A_role_re_import_changes_the_role_and_leaves_a_field_move_alone(bool real)
    {
        JsonElement p2 = RosterMember(real, "read roster after role re-import", "p2@example.com");
        p2.GetProperty("role").GetString().Should().Be("SquadLeader");
        p2.GetProperty("callsign").GetString().Should().Be("WOLF");
        p2.GetProperty("unit").GetString().Should().Be("1st Platoon (Blue)/Alpha");
        JsonElement p1 = RosterMember(real, "read roster after role re-import", "p1@example.com");
        p1.GetProperty("unit").GetString().Should().Be("1st Platoon (Blue)", "p1 was not in the re-import, so the move stays");
        p1.GetProperty("role").GetString().Should().Be("Soldier");
        JsonElement imp = On(real).Single(s => s.Name == "role re-import").Body!.Value;
        imp.GetProperty("updated").GetInt32().Should().Be(1);
        imp.GetProperty("added").GetInt32().Should().Be(0);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>The fields a record Planning reads has, that the JSON does not carry. Nested records and lists are followed.</summary>
    public static List<string> Missing(Type t, JsonElement json, string at)
    {
        var gone = new List<string>();
        Type? list = t.GetInterfaces().Append(t).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IReadOnlyList<>));
        if (list is not null)
        {
            if (json.ValueKind != JsonValueKind.Array) { gone.Add($"{at} (not an array)"); return gone; }
            int i = 0;
            foreach (JsonElement e in json.EnumerateArray()) gone.AddRange(Missing(list.GetGenericArguments()[0], e, $"{at}[{i++}]"));
            return gone;
        }
        if (!IsPlanningRecord(t)) return gone;
        if (json.ValueKind != JsonValueKind.Object) { gone.Add($"{at} (not an object)"); return gone; }
        ConstructorInfo ctor = t.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        foreach (ParameterInfo p in ctor.GetParameters())
        {
            string name = JsonNamingPolicy.CamelCase.ConvertName(p.Name!);
            if (!json.TryGetProperty(name, out JsonElement v)) { gone.Add($"{at}.{name}"); continue; }
            if (v.ValueKind == JsonValueKind.Null) continue;
            gone.AddRange(Missing(Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType, v, $"{at}.{name}"));
        }
        return gone;
    }

    private static bool IsPlanningRecord(Type t) =>
        t.IsClass && t.Namespace == "MilsimPlanning.Api.Send" || t.IsClass && t.Namespace == "MilsimPlanning.Api.Auth";

    /// <summary>Every property path in a JSON answer with its kind. List items share one path.</summary>
    public static Dictionary<string, string> Shape(JsonElement e, string at = "$", Dictionary<string, string>? into = null)
    {
        into ??= [];
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty p in e.EnumerateObject()) Shape(p.Value, $"{at}.{p.Name}", into);
                break;
            case JsonValueKind.Array:
                foreach (JsonElement i in e.EnumerateArray()) Shape(i, $"{at}[]", into);
                break;
            default:
                string kind = e.ValueKind is JsonValueKind.True or JsonValueKind.False ? "bool" : e.ValueKind.ToString().ToLowerInvariant();
                if (!into.TryGetValue(at, out string? old) || old == "null") into[at] = kind;
                break;
        }
        return into;
    }
}
