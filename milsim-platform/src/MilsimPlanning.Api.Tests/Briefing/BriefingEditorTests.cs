using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Briefing;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Briefing;

/// <summary>
/// The Briefing editor, B01 (#1023): the outline for an empty briefing, who can read a section, drafts that
/// readers never see, the section lock, the file limits, and Markdown with no raw HTML.
///
/// Every refusal here has a control next to it: a call that is refused for one caller and allowed for
/// another on the same section. Without the control, "refused" could be a section that was never there.
/// </summary>
public class BriefingEditorTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    private string P(string path = "") => $"api/plans/{_planId}/info-sections{path}";

    private async Task<Guid> CreateAsync(HttpClient c, string title, string? audience = null, bool? inTracking = null, string body = "Body.")
    {
        HttpResponseMessage res = await c.PostAsJsonAsync(P(), new { title, bodyMarkdown = body, audience, inTracking });
        res.StatusCode.Should().Be(HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await res.JsonAsync()).GetProperty("id").GetGuid();
    }

    private async Task PublishAsync(HttpClient c, Guid id) =>
        (await c.PostAsync(P($"/{id}/publish"), null)).StatusCode.Should().Be(HttpStatusCode.OK);

    private static async Task<string?> ReasonOf(HttpResponseMessage res) => await res.ReasonAsync();

    private async Task<JsonElement> ListAsync(HttpClient c) => await c.GetFromJsonAsync<JsonElement>(P());

    private static string[] Titles(JsonElement list) => list.EnumerateArray().Select(s => s.GetProperty("title").GetString()!).ToArray();

    private static JsonElement Section(JsonElement list, string title) =>
        list.EnumerateArray().Single(s => s.GetProperty("title").GetString() == title);

    // ── the empty state: "Add the outline" ───────────────────────────────────────────────────────

    [Fact]
    public async Task Add_the_outline_makes_the_five_starter_sections_as_drafts_into_an_empty_briefing_only()
    {
        HttpResponseMessage res = await _owner.Client.PostAsync(P("/outline"), null);
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        Titles(await res.JsonAsync()).Should().Equal("Situation", "Mission (OPORD)", "Schedule", "What to bring", "Rules");

        // They are drafts: staff see them, and a player sees nothing yet.
        JsonElement staff = await ListAsync(_owner.Client);
        staff.GetArrayLength().Should().Be(5);
        staff.EnumerateArray().Should().OnlyContain(s => s.GetProperty("publishedAt").ValueKind == JsonValueKind.Null);
        (Person player, _) = await _f.NewPlayerAsync(_planId);
        (await ListAsync(player.Client)).GetArrayLength().Should().Be(0);

        // A second press does not make a second "Situation".
        HttpResponseMessage again = await _owner.Client.PostAsync(P("/outline"), null);
        again.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ReasonOf(again)).Should().Be("briefingNotEmpty");
        (await ListAsync(_owner.Client)).GetArrayLength().Should().Be(5);

        // Staff only.
        (await player.Client.PostAsync(P("/outline"), null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        Person stranger = await _f.PersonAsync();
        (await stranger.Client.PostAsync(P("/outline"), null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ── co-leaders-only sections never go to Tracking ────────────────────────────────────────────

    [Fact]
    public async Task A_co_leaders_only_section_can_never_be_marked_for_Tracking()
    {
        // Creating one that way is refused.
        HttpResponseMessage create = await _owner.Client.PostAsJsonAsync(P(), new { title = "Annex", bodyMarkdown = "x", audience = "coLeaders", inTracking = true });
        create.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReasonOf(create)).Should().Be("coLeadersOnlyNotForTracking");

        // So is switching a section that IS in Tracking to co-leaders only, even when the request says nothing about Tracking.
        Guid inTracking = await CreateAsync(_owner.Client, "Rules", "everyone", inTracking: true);
        HttpResponseMessage narrow = await _owner.Client.PutAsJsonAsync(P($"/{inTracking}"), new { title = "Rules", bodyMarkdown = "x", audience = "coLeaders" });
        narrow.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReasonOf(narrow)).Should().Be("coLeadersOnlyNotForTracking");

        // And turning Tracking on for a co-leaders-only section.
        Guid staffOnly = await CreateAsync(_owner.Client, "Staff notes", "coLeaders");
        HttpResponseMessage turnOn = await _owner.Client.PutAsJsonAsync(P($"/{staffOnly}"), new { title = "Staff notes", bodyMarkdown = "x", inTracking = true });
        turnOn.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReasonOf(turnOn)).Should().Be("coLeadersOnlyNotForTracking");

        // Nothing was stored: the refused calls changed no row.
        JsonElement list = await ListAsync(_owner.Client);
        Section(list, "Rules").GetProperty("audience").GetString().Should().Be("everyone");
        Section(list, "Rules").GetProperty("inTracking").GetBoolean().Should().BeTrue();
        Section(list, "Staff notes").GetProperty("inTracking").GetBoolean().Should().BeFalse();

        // Controls: the same person can do the allowed forms of each call.
        (await _owner.Client.PutAsJsonAsync(P($"/{inTracking}"), new { title = "Rules", bodyMarkdown = "x", audience = "coLeaders", inTracking = false }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _owner.Client.PutAsJsonAsync(P($"/{staffOnly}"), new { title = "Staff notes", bodyMarkdown = "x", audience = "leaders", inTracking = true }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task An_unknown_audience_is_refused()
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(P(), new { title = "X", bodyMarkdown = "x", audience = "everybody" });
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReasonOf(res)).Should().Be("badAudience");
    }

    // ── the section lock ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_section_lock_stops_a_second_editor_until_the_first_leaves()
    {
        Person atlas = await _f.NewCoLeaderAsync(_planId);
        Guid id = await CreateAsync(_owner.Client, "Mission");

        HttpResponseMessage taken = await atlas.Client.PostAsync(P($"/{id}/lock"), null);
        taken.StatusCode.Should().Be(HttpStatusCode.OK);
        (await taken.JsonAsync()).GetProperty("mine").GetBoolean().Should().BeTrue();

        // Each reader of the list sees whose lock it is, and whether it is theirs.
        Section(await ListAsync(atlas.Client), "Mission").GetProperty("lock").GetProperty("mine").GetBoolean().Should().BeTrue();
        JsonElement seenByOwner = Section(await ListAsync(_owner.Client), "Mission").GetProperty("lock");
        seenByOwner.GetProperty("mine").GetBoolean().Should().BeFalse();
        seenByOwner.GetProperty("name").GetString().Should().NotBeNullOrWhiteSpace();

        // The owner is turned away from every way of changing the section.
        var attempts = new Dictionary<string, Func<Task<HttpResponseMessage>>>
        {
            ["lock"] = () => _owner.Client.PostAsync(P($"/{id}/lock"), null),
            ["update"] = () => _owner.Client.PutAsJsonAsync(P($"/{id}"), new { title = "Mission", bodyMarkdown = "overwritten" }),
            ["publish"] = () => _owner.Client.PostAsync(P($"/{id}/publish"), null),
            ["delete"] = () => _owner.Client.DeleteAsync(P($"/{id}")),
            ["release"] = () => _owner.Client.DeleteAsync(P($"/{id}/lock")),
            ["upload"] = () => _owner.Client.PostAsJsonAsync(P($"/{id}/attachments/upload-url"), new { fileName = "a.png", contentType = "image/png", fileSizeBytes = 100 }),
        };
        foreach ((string name, Func<Task<HttpResponseMessage>> call) in attempts)
        {
            HttpResponseMessage res = await call();
            res.StatusCode.Should().Be(HttpStatusCode.Conflict, $"{name} must be refused while ATLAS edits");
            (await ReasonOf(res)).Should().Be("sectionLocked", name);
        }
        Section(await ListAsync(_owner.Client), "Mission").GetProperty("bodyMarkdown").GetString().Should().Be("Body.", "nothing was overwritten");

        // Control: the holder's own save works, and once they release, the owner's does too.
        (await atlas.Client.PutAsJsonAsync(P($"/{id}"), new { title = "Mission", bodyMarkdown = "ATLAS wrote this" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await atlas.Client.DeleteAsync(P($"/{id}/lock"))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _owner.Client.PutAsJsonAsync(P($"/{id}"), new { title = "Mission", bodyMarkdown = "owner wrote this" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task A_lock_goes_after_ten_idle_minutes_and_a_save_counts_as_activity()
    {
        Person atlas = await _f.NewCoLeaderAsync(_planId);
        Guid id = await CreateAsync(_owner.Client, "Mission");
        (await atlas.Client.PostAsync(P($"/{id}/lock"), null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Six minutes in, ATLAS saves. That restarts the idle clock.
        _f.Clock.Advance(TimeSpan.FromMinutes(6));
        (await atlas.Client.PutAsJsonAsync(P($"/{id}"), new { title = "Mission", bodyMarkdown = "still here" })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Twelve minutes after the first lock, but only six after the save: still ATLAS's.
        _f.Clock.Advance(TimeSpan.FromMinutes(6));
        (await _owner.Client.PostAsync(P($"/{id}/lock"), null)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Ten idle minutes after the save, the lock is void and the owner can take it.
        _f.Clock.Advance(TimeSpan.FromMinutes(5));
        (await _owner.Client.PostAsync(P($"/{id}/lock"), null)).StatusCode.Should().Be(HttpStatusCode.OK);
        // ...and now ATLAS is the one turned away.
        (await atlas.Client.PutAsJsonAsync(P($"/{id}"), new { title = "Mission", bodyMarkdown = "late" })).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task The_lock_is_for_the_person_and_the_door_so_an_assistant_cannot_overwrite_the_open_editor()
    {
        Guid id = await CreateAsync(_owner.Client, "Mission");
        (await _owner.Client.PostAsync(P($"/{id}/lock"), null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // The SAME account, through an assistant's token, is a different editor.
        HttpClient assistant = _f.ClientWith(_f.Tracking.ApiToken(_owner.Id, _owner.Email, name: "Claude", scope: "write"));
        HttpResponseMessage res = await assistant.PutAsJsonAsync(P($"/{id}"), new { title = "Mission", bodyMarkdown = "from the assistant" });
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ReasonOf(res)).Should().Be("sectionLocked");

        // Control: the person's own editor is not turned away from its own lock.
        (await _owner.Client.PutAsJsonAsync(P($"/{id}"), new { title = "Mission", bodyMarkdown = "from the editor" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task A_staff_member_who_is_not_staff_cannot_take_a_lock()
    {
        Guid id = await CreateAsync(_owner.Client, "Mission");
        (Person leader, _) = await _f.NewPlayerAsync(_planId, "Dana Ruiz", "VIPER", UnitRole.SquadLeader);
        (await leader.Client.PostAsync(P($"/{id}/lock"), null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        Person stranger = await _f.PersonAsync();
        (await stranger.Client.PostAsync(P($"/{id}/lock"), null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _owner.Client.PostAsync(P($"/{id}/lock"), null)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ── files: 25 MB each, 150 MB per briefing ───────────────────────────────────────────────────

    private async Task<HttpResponseMessage> AskForSlotAsync(Guid sectionId, long bytes) =>
        await _owner.Client.PostAsJsonAsync(P($"/{sectionId}/attachments/upload-url"),
            new { fileName = "scoring.pdf", contentType = "application/pdf", fileSizeBytes = bytes });

    [Fact]
    public async Task A_file_may_be_25_MB_and_no_more()
    {
        Guid id = await CreateAsync(_owner.Client, "Rules");
        const long Mb = 1024 * 1024;

        HttpResponseMessage over = await AskForSlotAsync(id, 25 * Mb + 1);
        over.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReasonOf(over)).Should().Be("fileTooLarge");

        // Control: exactly 25 MB is accepted, so the refusal above is the limit and not a broken route.
        (await AskForSlotAsync(id, 25 * Mb)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_briefing_may_hold_150_MB_of_files_and_no_more()
    {
        Guid id = await CreateAsync(_owner.Client, "Rules");
        const long Mb = 1024 * 1024;

        // Six files of 24 MB are 144 MB, written straight to the table: the limit counts what is attached.
        await _f.DbAsync(async db =>
        {
            for (int i = 0; i < 6; i++)
                db.InfoSectionAttachments.Add(new InfoSectionAttachment
                {
                    InfoSectionId = id, R2Key = $"plans/{_planId}/{id}/seed{i}/file{i}.pdf",
                    FriendlyName = $"file{i}.pdf", ContentType = "application/pdf", FileSizeBytes = 24 * Mb,
                });
            await db.SaveChangesAsync();
            return 0;
        });

        HttpResponseMessage over = await AskForSlotAsync(id, 7 * Mb);
        over.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReasonOf(over)).Should().Be("briefingTooLarge");

        // Control: 6 MB brings the briefing to exactly 150 MB, which is allowed.
        (await AskForSlotAsync(id, 6 * Mb)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ── who reads what ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Readers_get_only_the_published_version_that_their_role_may_read()
    {
        Person atlas = await _f.NewCoLeaderAsync(_planId);
        Guid situation = await CreateAsync(_owner.Client, "Situation", "everyone", body: "OPFOR holds the ridge.");
        Guid annex = await CreateAsync(_owner.Client, "Leaders annex", "leaders");
        Guid staff = await CreateAsync(_owner.Client, "Staff notes", "coLeaders");
        await CreateAsync(_owner.Client, "Unfinished", "everyone");   // never published
        foreach (Guid id in new[] { situation, annex, staff }) await PublishAsync(_owner.Client, id);

        (Person player, _) = await _f.NewPlayerAsync(_planId, "Kai Lund");
        (Person squadLeader, _) = await _f.NewPlayerAsync(_planId, "Dana Ruiz", "VIPER", UnitRole.SquadLeader);
        (Person platoonLeader, _) = await _f.NewPlayerAsync(_planId, "Marcus Lee", "KNOX", UnitRole.PlatoonLeader);

        Titles(await ListAsync(player.Client)).Should().Equal("Situation");
        Titles(await ListAsync(squadLeader.Client)).Should().Equal("Situation", "Leaders annex");
        Titles(await ListAsync(platoonLeader.Client)).Should().Equal("Situation", "Leaders annex");
        // Staff see every section, including the one nobody has published.
        Titles(await ListAsync(atlas.Client)).Should().Equal("Situation", "Leaders annex", "Staff notes", "Unfinished");
        Titles(await ListAsync(_owner.Client)).Should().Equal("Situation", "Leaders annex", "Staff notes", "Unfinished");

        // The whole answer for a player never names the hidden sections.
        string playerJson = (await ListAsync(player.Client)).ToString();
        playerJson.Should().NotContain("Staff notes").And.NotContain("Leaders annex").And.NotContain("Unfinished");

        // An edit is a DRAFT: the player keeps reading what was published, and the owner is told it is unpublished.
        (await _owner.Client.PutAsJsonAsync(P($"/{situation}"), new { title = "Situation v2", bodyMarkdown = "New plan.", audience = "leaders" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        JsonElement still = Section(await ListAsync(player.Client), "Situation");
        still.GetProperty("bodyMarkdown").GetString().Should().Be("OPFOR holds the ridge.");
        still.GetProperty("audience").GetString().Should().Be("everyone");
        still.GetProperty("hasUnpublishedChanges").GetBoolean().Should().BeFalse("a player is not told about drafts");
        still.GetProperty("lock").ValueKind.Should().Be(JsonValueKind.Null, "a player never sees who is editing");
        Section(await ListAsync(_owner.Client), "Situation v2").GetProperty("hasUnpublishedChanges").GetBoolean().Should().BeTrue();

        // Publishing makes the change real, including the narrower audience: the player no longer reads it.
        await PublishAsync(_owner.Client, situation);
        Titles(await ListAsync(player.Client)).Should().BeEmpty();
        Titles(await ListAsync(squadLeader.Client)).Should().Equal("Situation v2", "Leaders annex");
        Section(await ListAsync(_owner.Client), "Situation v2").GetProperty("hasUnpublishedChanges").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task The_reader_view_gives_staff_the_published_text_not_the_draft()
    {
        Person atlas = await _f.NewCoLeaderAsync(_planId);
        Guid situation = await CreateAsync(_owner.Client, "Situation", "everyone", body: "OPFOR holds the ridge.");
        Guid annex = await CreateAsync(_owner.Client, "Leaders annex", "leaders", body: "Reserve at 11:00.");
        await CreateAsync(_owner.Client, "Unfinished", "everyone");   // never published
        foreach (Guid id in new[] { situation, annex }) await PublishAsync(_owner.Client, id);

        // An unpublished edit: new text, and a draft audience that would reach everyone.
        (await _owner.Client.PutAsJsonAsync(P($"/{annex}"), new { title = "Annex DRAFT", bodyMarkdown = "DRAFT ONLY text.", audience = "everyone" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Control: the EDITOR list still returns the draft, so the reader view is the one that differs.
        JsonElement editor = Section(await ListAsync(_owner.Client), "Annex DRAFT");
        editor.GetProperty("bodyMarkdown").GetString().Should().Be("DRAFT ONLY text.");
        Titles(await ListAsync(_owner.Client)).Should().Contain("Unfinished");

        foreach (HttpClient staff in new[] { _owner.Client, atlas.Client })
        {
            JsonElement view = await (await staff.GetAsync(P("?view=published"))).JsonAsync();
            Titles(view).Should().Equal("Situation", "Leaders annex");
            JsonElement a = Section(view, "Leaders annex");
            a.GetProperty("bodyMarkdown").GetString().Should().Be("Reserve at 11:00.");
            a.GetProperty("audience").GetString().Should().Be("leaders", "the PUBLISHED audience, not the draft one");
            a.GetProperty("hasUnpublishedChanges").GetBoolean().Should().BeFalse();
            a.GetProperty("lock").ValueKind.Should().Be(JsonValueKind.Null);
            view.ToString().Should().NotContain("DRAFT").And.NotContain("Unfinished");
        }

        // A plain player never gets the leaders-only section, in either list; a squad leader does (control).
        (Person player, _) = await _f.NewPlayerAsync(_planId, "Kai Lund");
        (Person squadLeader, _) = await _f.NewPlayerAsync(_planId, "Dana Ruiz", "VIPER", UnitRole.SquadLeader);
        JsonElement playerView = await (await player.Client.GetAsync(P("?view=published"))).JsonAsync();
        Titles(playerView).Should().Equal("Situation");
        playerView.ToString().Should().NotContain("Reserve").And.NotContain("DRAFT");
        Titles(await (await squadLeader.Client.GetAsync(P("?view=published"))).JsonAsync()).Should().Equal("Situation", "Leaders annex");
    }

    /// <summary>
    /// B02 (#1024): "changed since your last visit" needs each person's own last-opened moment. It is per
    /// account (one reader's visit does not clear another's), it starts empty, and a stranger cannot touch it.
    /// </summary>
    [Fact]
    public async Task Each_reader_has_their_own_last_visit_and_a_stranger_has_none()
    {
        (Person kai, _) = await _f.NewPlayerAsync(_planId, "Kai Lund");
        (Person dana, _) = await _f.NewPlayerAsync(_planId, "Dana Ruiz");

        (await kai.Client.GetFromJsonAsync<JsonElement>(P("/visit"))).GetProperty("lastSeenAt").ValueKind.Should().Be(JsonValueKind.Null);

        HttpResponseMessage marked = await kai.Client.PostAsync(P("/visit"), null);
        marked.StatusCode.Should().Be(HttpStatusCode.OK);
        (await kai.Client.GetFromJsonAsync<JsonElement>(P("/visit"))).GetProperty("lastSeenAt").ValueKind.Should().Be(JsonValueKind.String);
        // The control: Dana never opened it, so Kai's visit must not show on Dana's row.
        (await dana.Client.GetFromJsonAsync<JsonElement>(P("/visit"))).GetProperty("lastSeenAt").ValueKind.Should().Be(JsonValueKind.Null);

        // A second mark moves the moment forward on the same row; it does not add a second one.
        (await kai.Client.PostAsync(P("/visit"), null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _f.DbAsync(db => db.BriefingVisits.CountAsync(v => v.FactionPlanId == _planId))).Should().Be(1);

        (_, _, HttpClient stranger, _) = await _f.NewUserAsync();
        (await stranger.GetAsync(P("/visit"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.PostAsync(P("/visit"), null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private async Task<Guid> AttachAsync(Guid sectionId)
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
        JsonElement slot = await (await _owner.Client.PostAsJsonAsync(P($"/{sectionId}/attachments/upload-url"),
            new { fileName = "map.png", contentType = "image/png", fileSizeBytes = png.Length })).JsonAsync();
        (await _owner.Client.PutAsync(slot.GetProperty("presignedPutUrl").GetString()!, new ByteArrayContent(png))).StatusCode.Should().Be(HttpStatusCode.OK);
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(P($"/{sectionId}/attachments/confirm"),
            new { r2Key = slot.GetProperty("r2Key").GetString(), friendlyName = "Map", contentType = "image/png", fileSizeBytes = png.Length });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await res.JsonAsync()).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task A_file_of_a_section_you_may_not_read_is_not_found()
    {
        Guid open = await CreateAsync(_owner.Client, "Open", "everyone");
        Guid staff = await CreateAsync(_owner.Client, "Staff", "coLeaders");
        Guid leaders = await CreateAsync(_owner.Client, "Leaders", "leaders");
        Guid draft = await CreateAsync(_owner.Client, "Draft", "everyone");
        var files = new Dictionary<string, (Guid Section, Guid File)>();
        foreach ((string name, Guid sec) in new[] { ("open", open), ("staff", staff), ("leaders", leaders), ("draft", draft) })
            files[name] = (sec, await AttachAsync(sec));
        foreach (Guid sec in new[] { open, staff, leaders }) await PublishAsync(_owner.Client, sec);   // "draft" stays a draft

        (Person player, _) = await _f.NewPlayerAsync(_planId, "Kai Lund");
        (Person squadLeader, _) = await _f.NewPlayerAsync(_planId, "Dana Ruiz", "VIPER", UnitRole.SquadLeader);

        async Task<HttpStatusCode> Fetch(HttpClient c, string key) =>
            (await c.GetAsync(P($"/{files[key].Section}/attachments/{files[key].File}/download-url"))).StatusCode;

        // The control first: a player reads the file of a published, everyone section.
        (await Fetch(player.Client, "open")).Should().Be(HttpStatusCode.OK);
        (await Fetch(player.Client, "staff")).Should().Be(HttpStatusCode.NotFound);
        (await Fetch(player.Client, "leaders")).Should().Be(HttpStatusCode.NotFound);
        (await Fetch(player.Client, "draft")).Should().Be(HttpStatusCode.NotFound);

        (await Fetch(squadLeader.Client, "leaders")).Should().Be(HttpStatusCode.OK);
        (await Fetch(squadLeader.Client, "staff")).Should().Be(HttpStatusCode.NotFound);

        // The file itself, not only its URL: a player who guesses the file route is refused too.
        (await player.Client.GetAsync(P($"/{files["staff"].Section}/attachments/{files["staff"].File}/file"))).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Staff read all of them, including the draft's.
        foreach (string key in files.Keys) (await Fetch(_owner.Client, key)).Should().Be(HttpStatusCode.OK, key);
    }

    [Fact]
    public async Task Removing_a_file_takes_it_from_the_section_and_from_readers_and_the_lock_applies()
    {
        Person atlas = await _f.NewCoLeaderAsync(_planId);
        Guid section = await CreateAsync(_owner.Client, "Rules");
        Guid file = await AttachAsync(section);
        await PublishAsync(_owner.Client, section);
        (Person player, _) = await _f.NewPlayerAsync(_planId, "Kai Lund");
        string url = P($"/{section}/attachments/{file}");

        // A player may not remove it, and a stranger does not learn it exists. Control: the file is still there after both.
        (await player.Client.DeleteAsync(url)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        Person stranger = await _f.PersonAsync();
        (await stranger.Client.DeleteAsync(url)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        Section(await ListAsync(player.Client), "Rules").GetProperty("attachments").GetArrayLength().Should().Be(1);

        // While ATLAS holds the section, the owner cannot remove the file.
        (await atlas.Client.PostAsync(P($"/{section}/lock"), null)).EnsureSuccessStatusCode();
        HttpResponseMessage locked = await _owner.Client.DeleteAsync(url);
        locked.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ReasonOf(locked)).Should().Be("sectionLocked");
        (await atlas.Client.DeleteAsync(P($"/{section}/lock"))).EnsureSuccessStatusCode();

        (await _owner.Client.DeleteAsync(url)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        Section(await ListAsync(player.Client), "Rules").GetProperty("attachments").GetArrayLength().Should().Be(0);
        (await _owner.Client.DeleteAsync(url)).StatusCode.Should().Be(HttpStatusCode.NotFound, "it is already gone");
    }

    // ── publishing ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Publishing_records_when_and_by_whom()
    {
        Guid id = await CreateAsync(_owner.Client, "Mission");
        Section(await ListAsync(_owner.Client), "Mission").GetProperty("publishedAt").ValueKind.Should().Be(JsonValueKind.Null);

        _f.Clock.Advance(TimeSpan.FromMinutes(3));
        HttpResponseMessage res = await _owner.Client.PostAsync(P($"/{id}/publish"), null);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement published = await res.JsonAsync();
        published.GetProperty("publishedAt").GetDateTimeOffset().Should().Be(_f.Clock.GetUtcNow());
        published.GetProperty("publishedBy").GetString().Should().NotBeNullOrWhiteSpace();
        published.GetProperty("hasUnpublishedChanges").GetBoolean().Should().BeFalse();

        var log = await _f.DbAsync(db => db.PlanActivities.Where(a => a.FactionPlanId == _planId).Select(a => a.Action).ToListAsync());
        log.Should().Contain("briefing.sectionPublished");
    }

    // ── Markdown with no raw HTML ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Raw_html_is_stripped_from_a_title_and_a_body_when_they_are_saved()
    {
        Guid id = await CreateAsync(_owner.Client, "<b>Mission</b>", body: "<script>alert(1)</script>**Hold** <img src=x onerror=alert(2)>the ridge. See <https://example.com/rules>.");
        JsonElement saved = Section(await ListAsync(_owner.Client), "Mission");
        saved.GetProperty("bodyMarkdown").GetString().Should().Be("alert(1)**Hold** the ridge. See <https://example.com/rules>.");

        // An update goes through the same strip.
        (await _owner.Client.PutAsJsonAsync(P($"/{id}"), new { title = "Mission", bodyMarkdown = "<iframe src=x></iframe>Hold." })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        Section(await ListAsync(_owner.Client), "Mission").GetProperty("bodyMarkdown").GetString().Should().Be("Hold.");

        // A title that is only a tag has nothing left, so it is a blank title.
        HttpResponseMessage blank = await _owner.Client.PostAsJsonAsync(P(), new { title = "<br>", bodyMarkdown = "x" });
        blank.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReasonOf(blank)).Should().Be("titleBlank");
    }

    [Theory]
    [InlineData("<b>Hold</b> the ridge", "Hold the ridge")]
    [InlineData("<script>alert(1)</script>Go", "alert(1)Go")]
    [InlineData("a<!-- hidden -->b", "ab")]
    [InlineData("<img src=x onerror=alert(1)>Hi", "Hi")]
    [InlineData("<![CDATA[x]]>", "")]
    [InlineData("<scr<b>ipt>alert(1)</script>", "ipt>alert(1)")]   // the second pass: a first pass must not leave a tag behind
    [InlineData("Read <https://example.com/rules> now", "Read <https://example.com/rules> now")]
    [InlineData("Mail <chief@example.com>", "Mail <chief@example.com>")]
    [InlineData("5 < 10 and I <3 you", "5 < 10 and I <3 you")]
    [InlineData("## Heading\n- one\n- two", "## Heading\n- one\n- two")]
    public void StripHtml_removes_tags_and_keeps_markdown(string input, string expected) =>
        MarkdownText.StripHtml(input).Should().Be(expected);

    [Fact]
    public void StripHtml_keeps_null_and_empty()
    {
        MarkdownText.StripHtml(null).Should().BeNull();
        MarkdownText.StripHtml("").Should().BeEmpty();
    }
}
