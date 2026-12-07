using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Import;

/// <summary>
/// "Match columns" sends the leader's choices back with the file (#1001, board R03).
///
/// <para>The FILE is re-sent, not the preview it produced. The rows a preview was built from never
/// leave the server: a ticket export carries card digits and a billing address, and a preview the
/// browser could replay would have to hold them first.</para>
/// </summary>
public class ColumnOverrideTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    private const string Csv =
        "full_name,email,zz_label,t_shirt\n" +
        "Dana Ruiz,dana.ruiz@example.com,VIPER,L\n" +
        "Sam Patel,sam.patel@example.com,DUKE,M\n";

    private async Task<JsonElement> UploadAsync(string csv, string? overrides)
    {
        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(csv));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        content.Add(file, "file", "signups.csv");
        if (overrides is not null) content.Add(new StringContent(overrides), "overrides");

        HttpResponseMessage res = await _owner.Client.PostAsync(
            $"api/plans/{_planId}/import/preview?allSides=true", content);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string FieldOf(JsonElement preview, string column) => preview
        .GetProperty("columns").EnumerateArray()
        .First(c => c.GetProperty("sourceColumn").GetString() == column)
        .GetProperty("field").GetString()!;

    [Fact]
    public async Task A_column_the_matcher_does_not_know_is_left_out_until_the_leader_picks_it()
    {
        JsonElement guessed = await UploadAsync(Csv, null);

        // The guess really is wrong to start with, or the correction below proves nothing.
        FieldOf(guessed, "zz_label").Should().NotBe("Callsign");
        guessed.GetProperty("players").EnumerateArray()
            .Should().OnlyContain(p => p.GetProperty("callsign").ValueKind == JsonValueKind.Null);

        int index = guessed.GetProperty("columns").EnumerateArray()
            .First(c => c.GetProperty("sourceColumn").GetString() == "zz_label")
            .GetProperty("index").GetInt32();

        JsonElement fixedUp = await UploadAsync(Csv, $$"""{"{{index}}":"Callsign"}""");

        FieldOf(fixedUp, "zz_label").Should().Be("Callsign");
        fixedUp.GetProperty("players").EnumerateArray()
            .Select(p => p.GetProperty("callsign").GetString())
            .Should().BeEquivalentTo(["VIPER", "DUKE"]);
    }

    [Fact]
    public async Task An_override_onto_a_payment_column_is_refused_rather_than_obeyed()
    {
        const string withCard = "Attendee Name,Attendee Email,Card,Billing Address\n"
                              + "Dana Ruiz,dana.ruiz@example.com,**** 4242,1 Example Road\n";

        JsonElement first = await UploadAsync(withCard, null);
        JsonElement card = first.GetProperty("columns").EnumerateArray()
            .First(c => c.GetProperty("sourceColumn").GetString() == "Card");
        card.GetProperty("isLocked").GetBoolean().Should().BeTrue();
        card.GetProperty("exampleValues").GetArrayLength().Should().Be(0, "a locked column's values never leave the library");

        int index = card.GetProperty("index").GetInt32();
        JsonElement forced = await UploadAsync(withCard, $$"""{"{{index}}":"Callsign"}""");

        FieldOf(forced, "Card").Should().Be("DoNotImport", "payment data cannot be mapped into a player field");
        forced.GetProperty("issues").EnumerateArray()
            .Should().Contain(i => i.GetProperty("kind").GetString() == "LockedColumn");
    }

    [Fact]
    public async Task Overrides_that_cannot_be_read_are_refused_rather_than_ignored()
    {
        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(Csv));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        content.Add(file, "file", "signups.csv");
        content.Add(new StringContent("not json at all"), "overrides");

        HttpResponseMessage res = await _owner.Client.PostAsync($"api/plans/{_planId}/import/preview", content);

        /* IGNORING IT would import the file with the engine's own guesses and tell the leader their
         * correction was applied. That is the one outcome this screen exists to prevent. */
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_enums_travel_as_names_so_a_reordered_enum_cannot_remap_every_column()
    {
        JsonElement preview = await UploadAsync(Csv, null);
        FieldOf(preview, "full_name").Should().Be("Name");
        FieldOf(preview, "email").Should().Be("Email");
        preview.GetProperty("sourceKind").GetString().Should().NotBeNullOrWhiteSpace();
    }
}
