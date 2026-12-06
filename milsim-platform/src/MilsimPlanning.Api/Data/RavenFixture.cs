using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MilsimPlanning.Api.Data;

/// <summary>
/// The one fixture (#985): Task Force Raven, read from the embedded <c>fixtures/raven.json</c>.
///
/// Before this, the same two identities were written out in five places across three languages —
/// the dev seed, the fake Tracking server and two Playwright specs — and nothing checked that they
/// agreed. A changed password surfaced as a sign-in test failing for no visible reason.
///
/// It is embedded rather than read from disk so a missing or mistyped path fails the build, not a
/// container start in an environment nobody is watching.
/// </summary>
public static class RavenFixture
{
    public sealed record FixtureAccount(
        [property: JsonPropertyName("key")] string Key,
        [property: JsonPropertyName("id")] Guid Id,
        [property: JsonPropertyName("email")] string Email,
        [property: JsonPropertyName("displayName")] string DisplayName,
        [property: JsonPropertyName("callsign")] string Callsign,
        [property: JsonPropertyName("role")] string Role);

    public sealed record FixturePlan(
        [property: JsonPropertyName("key")] string Key,
        [property: JsonPropertyName("id")] Guid Id,
        [property: JsonPropertyName("sideName")] string SideName,
        [property: JsonPropertyName("shortName")] string ShortName);

    private sealed record Root(
        [property: JsonPropertyName("accounts")] IReadOnlyList<FixtureAccount> Accounts,
        [property: JsonPropertyName("plans")] IReadOnlyList<FixturePlan> Plans);

    private static readonly Root Data = Load();

    public static IReadOnlyList<FixtureAccount> Accounts => Data.Accounts;
    public static IReadOnlyList<FixturePlan> Plans => Data.Plans;

    /// <summary>The account with this key, or a failure naming the key — never a silent null.</summary>
    public static FixtureAccount Account(string key) =>
        Accounts.FirstOrDefault(a => a.Key == key)
        ?? throw new InvalidOperationException($"fixtures/raven.json has no account '{key}'");

    public static FixturePlan Plan(string key) =>
        Plans.FirstOrDefault(p => p.Key == key)
        ?? throw new InvalidOperationException($"fixtures/raven.json has no plan '{key}'");

    private static Root Load()
    {
        Assembly asm = typeof(RavenFixture).Assembly;
        string name = asm.GetManifestResourceNames().Single(n => n.EndsWith("raven.json", StringComparison.Ordinal));
        using Stream stream = asm.GetManifestResourceStream(name)!;

        Root root = JsonSerializer.Deserialize<Root>(stream)
            ?? throw new InvalidOperationException("fixtures/raven.json did not parse");

        /* An empty fixture is worse than a missing one: the seed would run, write nothing, and every
         * screen would come up blank with no error to chase. */
        if (root.Accounts.Count == 0 || root.Plans.Count == 0)
            throw new InvalidOperationException("fixtures/raven.json has no accounts or no plans");

        return root;
    }
}
