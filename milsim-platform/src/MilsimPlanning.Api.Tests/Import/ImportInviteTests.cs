using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MilsimPlanning.Api.Email;
using MilsimPlanning.Api.Import;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Import;

/// <summary>
/// "Email them the link now" is UNTICKED (#1001, boards C03 and R04).
///
/// <para>The box is a default, and a default that mails a ticket list cannot be taken back. These
/// tests hold the one promise the boards make in writing: nobody is emailed by an import that was
/// not asked to email anybody, and an import that WAS asked emails exactly the people it added.</para>
/// </summary>
public class ImportInviteTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    /// <summary>A sign-up sheet with a header row, which is what a leader pastes out of a form.</summary>
    private const string Paste =
        "Name,Email\n"
        + "Dana Ruiz,dana.ruiz@example.com\n"
        + "Sam Patel,sam.patel@example.com\n"
        + "Rae Lin,rae.lin@example.com\n";

    private async Task<JsonElement> PreviewAsync(string text)
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/import/preview-text", new { text });
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<JsonElement> CommitAsync(JsonElement preview, bool email)
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/import/commit{(email ? "?email=true" : string.Empty)}", preview);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>A list bigger than the cap, which a real ticket export easily is.</summary>
    private static string BigPaste(int rows)
    {
        var sb = new System.Text.StringBuilder("Name,Email\n");
        for (int i = 0; i < rows; i++) sb.Append($"Player {i},player{i}@example.com\n");
        return sb.ToString();
    }

    [Fact]
    public async Task Over_the_cap_the_whole_import_is_refused_and_nothing_is_stored()
    {
        /* THE FAULT THIS GUARDS. The cap used to fire AFTER the rows were saved, so a leader
         * got an error for an import that had actually happened. The obvious next move is to
         * try again, and the second run says every name is already there.
         *
         * Nothing half-happens now: over the cap, no rows and no mail. */
        JsonElement preview = await PreviewAsync(BigPaste(ImportCommitService.MaxInvitesPerImport + 1));

        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/import/commit?email=true", preview);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        string body = await res.Content.ReadAsStringAsync();
        body.Should().Contain("Untick the box", "the message must say what the leader can do");

        int stored = await _f.DbAsync(async db => await db.EventPlayers
            .CountAsync(x => x.FactionPlanId == _planId && x.Email != null && x.Email.StartsWith("player")));
        stored.Should().Be(0, "a refused import stores nothing");

        /* Give the queue a moment. An assertion that runs before the worker could have sent
         * would pass whatever this code did. */
        await Task.Delay(500);
        /* NOT "the outbox is empty": the test account's own confirmation mail is in there, and
         * asserting an empty outbox fails for a reason that has nothing to do with the import.
         * What matters is that none of the imported people were mailed. */
        _f.Email.Sent.Should().NotContain(m => m.To.StartsWith("player"),
            "a refused import mails nobody it would have added");
    }

    [Fact]
    public async Task The_same_list_without_the_email_box_imports_fine()
    {
        /* The control. Without it, "refuse every big import" passes the test above and a leader
         * can never import a real ticket export at all. */
        JsonElement preview = await PreviewAsync(BigPaste(ImportCommitService.MaxInvitesPerImport + 1));
        JsonElement made = await CommitAsync(preview, email: false);

        made.GetProperty("added").GetInt32().Should().Be(ImportCommitService.MaxInvitesPerImport + 1);
        await Task.Delay(500);
        _f.Email.Sent.Should().NotContain(m => m.To.StartsWith("player"),
            "nobody asked for email");
    }

    [Fact]
    public async Task An_import_that_was_not_asked_to_email_emails_nobody()
    {
        JsonElement preview = await PreviewAsync(Paste);

        // The addresses REALLY are there. Without this the test passes on an import of nothing.
        preview.GetProperty("summary").GetProperty("withEmail").GetInt32()
            .Should().Be(3, "all three pasted lines carry an address");

        JsonElement result = await CommitAsync(preview, email: false);
        result.GetProperty("added").GetInt32().Should().Be(3);
        result.GetProperty("emailed").GetInt32().Should().Be(0);

        /* Give the queue a moment. An assertion that runs before the worker could have sent would
         * pass whatever this code did, which is no assertion at all. */
        await Task.Delay(500);
        _f.Email.Sent.Should().NotContain(m => m.To == "dana.ruiz@example.com");
    }

    [Fact]
    public async Task Ticking_the_box_emails_the_players_the_import_added()
    {
        JsonElement preview = await PreviewAsync(Paste);
        JsonElement result = await CommitAsync(preview, email: true);

        result.GetProperty("added").GetInt32().Should().Be(3);
        result.GetProperty("emailed").GetInt32().Should().Be(3);

        OutgoingEmail mail = await _f.Email.WaitForAsync(m => m.To == "dana.ruiz@example.com");
        mail.Text.Should().Contain("https://blufor.example.invalid/plan/join/", "the email is the side's link or it is pointless");
        mail.Text.Should().NotContain("/plan/plan/", "the base already ends in /plan (#1270)");
    }

    [Fact]
    public async Task A_second_import_of_the_same_list_emails_nobody_new()
    {
        await CommitAsync(await PreviewAsync(Paste), email: true);
        await _f.Email.WaitForAsync(m => m.To == "rae.lin@example.com");
        int before = _f.Email.Sent.Count;

        /* THE SAME FILE AGAIN is the normal case: a leader exports the ticket list after more
         * sales. Nobody already on the side may be mailed a second time. */
        JsonElement again = await CommitAsync(await PreviewAsync(Paste), email: true);
        again.GetProperty("added").GetInt32().Should().Be(0);
        again.GetProperty("emailed").GetInt32().Should().Be(0);

        await Task.Delay(500);
        _f.Email.Sent.Count.Should().Be(before);
    }

    [Fact]
    public async Task Places_to_claim_are_never_emailed_because_they_have_no_address()
    {
        JsonElement preview = await PreviewAsync("Omar Haddad\nTom Reed");
        preview.GetProperty("summary").GetProperty("placesToClaim").GetInt32()
            .Should().Be(2, "names with no address become places to claim");

        JsonElement result = await CommitAsync(preview, email: true);
        result.GetProperty("placesToClaim").GetInt32().Should().Be(2);
        result.GetProperty("emailed").GetInt32().Should().Be(0);
    }
}
