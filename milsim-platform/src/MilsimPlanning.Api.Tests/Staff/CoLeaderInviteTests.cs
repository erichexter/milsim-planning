using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MilsimPlanning.Api.Data.Entities;
using MilsimPlanning.Api.Tests.Fixtures;

namespace MilsimPlanning.Api.Tests.Staff;

/// <summary>
/// #1010, board A05: inviting a co-leader, and accepting.
/// </summary>
public class CoLeaderInviteTests(PostgreSqlFixture pg) : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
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

    /// <summary>
    /// An invitation to this address, and the token from the EMAIL it sent. The reply holds no token (#1225):
    /// a real invitee has only the email, so a test that read the reply handed itself what the product never delivered.
    /// </summary>
    private async Task<string> InviteAsync(string email)
    {
        int before = _f.Email.Sent.Count(m => m.To == email);
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/staff/invites", new { email });
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).TryGetProperty("token", out _).Should().BeFalse();
        return TokenFromEmail(_f.Email.Sent.Where(m => m.To == email).Skip(before).Single());
    }

    private static string TokenFromEmail(MilsimPlanning.Api.Email.OutgoingEmail mail)
    {
        System.Text.RegularExpressions.Match m =
            System.Text.RegularExpressions.Regex.Match(mail.Text, @"/plan/staff-invite/(\S+)");
        m.Success.Should().BeTrue("the email carries the accept link");
        return m.Groups[1].Value;
    }

    /// <summary>
    /// #1381: the email link had "/plan" twice (".../plan/plan/staff-invite/…"), so it did not open. The
    /// production value of Planning:PublicBaseUrl ends in "/plan"; the link must have "/plan/" ONE time with
    /// that value, with a trailing slash, and with a base that has no "/plan" at all. The old token regex
    /// matched "/plan/staff-invite/" inside "/plan/plan/staff-invite/", so it never saw the fault.
    /// </summary>
    [Theory]
    [InlineData("https://blufor.hexception.com/plan")]
    [InlineData("https://blufor.hexception.com/plan/")]
    [InlineData("https://blufor.hexception.com")]
    [InlineData("https://blufor.hexception.com/")]
    public async Task The_invite_email_link_has_the_plan_prefix_one_time(string publicBase)
    {
        await using var f = new PlanningApiFactory(pg.ConnectionString,
            new Dictionary<string, string?> { ["Planning:PublicBaseUrl"] = publicBase });
        (Person owner, Guid planId) = await f.NewPlanAsync(confirmOwner: true);

        (await owner.Client.PostAsJsonAsync($"api/plans/{planId}/staff/invites", new { email = "jo.park@example.com" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        MilsimPlanning.Api.Email.OutgoingEmail mail = f.Email.Sent.Single(m => m.To == "jo.park@example.com");

        string link = System.Text.RegularExpressions.Regex.Match(mail.Text, @"https?://\S+").Value;
        link.Should().MatchRegex(@"^https://blufor\.hexception\.com/plan/staff-invite/[^/\s]+$");
        System.Text.RegularExpressions.Regex.Matches(mail.Text, "/plan/").Count.Should().Be(1);
        mail.Text.Should().NotContain("/plan/plan/");
        // The HTML part carries the same link.
        mail.Html.Should().Contain(link).And.NotContain("/plan/plan/");
    }

    [Fact]
    public async Task The_invite_email_names_the_side_the_sender_and_the_expiry()
    {
        await InviteAsync("jo.park@example.com");
        MilsimPlanning.Api.Email.OutgoingEmail mail = _f.Email.Sent.Single(m => m.To == "jo.park@example.com");
        mail.Text.Should().Contain("Task Force Raven");
        mail.Text.Should().Contain("UTC", "the expiry is stated");
        mail.Subject.Should().Contain("co-lead");
    }

    [Fact]
    public async Task A_failed_send_is_reported_not_hidden()
    {
        // Control: the happy path above says emailSent true.
        HttpResponseMessage ok = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/staff/invites", new { email = "ok@example.com" });
        (await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("emailSent").GetBoolean().Should().BeTrue();

        _f.Email.Fail = true;
        try
        {
            HttpResponseMessage res = await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/staff/invites", new { email = "lost@example.com" });
            res.StatusCode.Should().Be(HttpStatusCode.OK);
            (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("emailSent").GetBoolean().Should().BeFalse();
        }
        finally { _f.Email.Fail = false; }
    }

    /// <summary>
    /// Built-in diagnostics: the send and the failure each log a code with the plan id, and never the address
    /// or the token (the token is the whole secret of the link).
    /// </summary>
    [Fact]
    public async Task The_send_and_the_failure_log_codes_without_the_address_or_the_token()
    {
        string token = await InviteAsync("logged.ok@example.com");
        _f.Email.Fail = true;
        try { await _owner.Client.PostAsJsonAsync($"api/plans/{_planId}/staff/invites", new { email = "logged.lost@example.com" }); }
        finally { _f.Email.Fail = false; }

        string[] lines = _f.Logs.Lines.Where(l => l.Contains("staffInvite.")).ToArray();
        lines.Should().Contain(l => l.Contains($"staffInvite.emailSent plan={_planId}"));
        lines.Should().Contain(l => l.Contains($"staffInvite.emailFailed plan={_planId}"));
        string all = string.Join("\n", _f.Logs.Lines);
        all.Should().NotContain("logged.ok@example.com").And.NotContain("logged.lost@example.com").And.NotContain(token);
    }

    [Fact]
    public async Task The_token_is_never_stored_only_its_hash()
    {
        string token = await InviteAsync("jo.park@example.com");

        StaffInvite invite = await _f.DbAsync(async db =>
            await db.StaffInvites.AsNoTracking().FirstAsync(i => i.FactionPlanId == _planId));

        invite.TokenHash.Should().NotBe(token, "storing it would make the table a list of passwords");
        JsonSerializer.Serialize(invite).Should().NotContain(token);
    }

    [Fact]
    public async Task Accepting_makes_them_a_co_leader()
    {
        // The positive control for every refusal below.
        Person jo = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(jo.Client, jo.Email);
        string token = await InviteAsync(jo.Email);

        HttpResponseMessage res = await jo.Client.PostAsync($"api/staff-invites/{token}/accept", null);
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        FactionStaff row = await _f.DbAsync(async db =>
            await db.FactionStaff.AsNoTracking().FirstAsync(s => s.FactionPlanId == _planId && s.AccountId == jo.Id));
        row.Role.Should().Be(StaffRole.CoLeader);

        // And the access is real, not just a row: she can read the staff table now.
        (await jo.Client.GetAsync($"api/plans/{_planId}/staff")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task An_unconfirmed_account_cannot_accept()
    {
        /* The criterion names ClaimPathGuard, and it is the right tool: a co-leader reads every
         * address on the roster and sends mail as this side. */
        string token = await InviteAsync("whoever@example.com");

        await ClaimPathGuard.RefusesAnUnconfirmedAccountAsync(
            "a co-leader invite",
            c => c.PostAsync($"api/staff-invites/{token}/accept", null),
            _f);
    }

    [Fact]
    public async Task A_confirmed_account_is_not_refused_by_the_gate()
    {
        /* The other half. Without it "refuses everybody" passes the test above and the feature is
         * simply broken. The invitation is addressed to the account the guard makes, so the only
         * thing that can refuse this call is the gate. */
        (Guid _, string email, HttpClient confirmed, string _) = await _f.NewUserAsync();
        await _f.ConfirmEmailAsync(confirmed, email);
        string token = await InviteAsync(email);

        await ClaimPathGuard.AllowsAConfirmedAccountAsync(
            "a co-leader invite",
            _ => confirmed.PostAsync($"api/staff-invites/{token}/accept", null),
            _f);
    }

    [Fact]
    public async Task Only_the_address_it_was_sent_to_can_accept()
    {
        /* The board puts "Not you? Switch account" next to the signed-in name for this: a link
         * forwarded to a colleague, opened by whoever is signed in, would put the wrong person on
         * the side. */
        string token = await InviteAsync("jo.park@example.com");

        Person somebodyElse = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(somebodyElse.Client, somebodyElse.Email);

        HttpResponseMessage res = await somebodyElse.Client.PostAsync($"api/staff-invites/{token}/accept", null);

        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await res.Content.ReadAsStringAsync()).Should().Contain("wrongAccount");

        int staff = await _f.DbAsync(async db =>
            await db.FactionStaff.CountAsync(s => s.FactionPlanId == _planId));
        staff.Should().Be(1, "only the owner");
    }

    [Fact]
    public async Task An_invitation_works_once()
    {
        Person jo = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(jo.Client, jo.Email);
        string token = await InviteAsync(jo.Email);

        (await jo.Client.PostAsync($"api/staff-invites/{token}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await jo.Client.PostAsync($"api/staff-invites/{token}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.NotFound, "single use");
    }

    [Fact]
    public async Task Declining_does_not_make_them_staff()
    {
        Person jo = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(jo.Client, jo.Email);
        string token = await InviteAsync(jo.Email);

        (await jo.Client.PostAsync($"api/staff-invites/{token}/decline", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        bool staff = await _f.DbAsync(async db =>
            await db.FactionStaff.AnyAsync(s => s.FactionPlanId == _planId && s.AccountId == jo.Id));
        staff.Should().BeFalse();

        (await jo.Client.PostAsync($"api/staff-invites/{token}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.NotFound, "an answered invitation is closed");
    }

    [Fact]
    public async Task An_expired_invitation_does_not_work()
    {
        Person jo = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(jo.Client, jo.Email);
        string token = await InviteAsync(jo.Email);

        await _f.DbAsync(async db =>
        {
            StaffInvite i = await db.StaffInvites.FirstAsync(x => x.FactionPlanId == _planId);
            i.ExpiresAt = _f.Clock.GetUtcNow().AddDays(-1);
            return await db.SaveChangesAsync();
        });

        (await jo.Client.PostAsync($"api/staff-invites/{token}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.NotFound, "the board says it expires in 14 days");
    }

    [Fact]
    public async Task A_withdrawn_invitation_does_not_work()
    {
        Person jo = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(jo.Client, jo.Email);
        string token = await InviteAsync(jo.Email);

        JsonElement view = await _owner.Client.GetFromJsonAsync<JsonElement>($"api/plans/{_planId}/staff");
        Guid inviteId = view.GetProperty("invites")[0].GetProperty("id").GetGuid();

        (await _owner.Client.DeleteAsync($"api/plans/{_planId}/staff/invites/{inviteId}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await jo.Client.PostAsync($"api/staff-invites/{token}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Every_unusable_link_gives_the_same_answer()
    {
        // Unknown, answered, withdrawn, out of time: one message, so a wrong token teaches nothing.
        Person jo = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(jo.Client, jo.Email);
        string expired = await InviteAsync(jo.Email);
        await _f.DbAsync(async db =>
        {
            StaffInvite i = await db.StaffInvites.FirstAsync(x => x.FactionPlanId == _planId);
            i.ExpiresAt = _f.Clock.GetUtcNow().AddDays(-1);
            return await db.SaveChangesAsync();
        });

        HttpResponseMessage a = await jo.Client.PostAsync($"api/staff-invites/{expired}/accept", null);
        HttpResponseMessage b = await jo.Client.PostAsync("api/staff-invites/never-existed/accept", null);

        a.StatusCode.Should().Be(HttpStatusCode.NotFound);
        b.StatusCode.Should().Be(a.StatusCode);
        (await b.Content.ReadAsStringAsync()).Should().Be(await a.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Sending_it_again_replaces_the_link()
    {
        /* The first one went to spam. Two live links to one invitation is one more than anybody
         * needs, and the old one must stop working. */
        string first = await InviteAsync("jo.park@example.com");
        string second = await InviteAsync("jo.park@example.com");

        second.Should().NotBe(first);

        int invites = await _f.DbAsync(async db =>
            await db.StaffInvites.CountAsync(i => i.FactionPlanId == _planId));
        invites.Should().Be(1, "one invitation, not two");

        Person jo = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(jo.Client, jo.Email);
        (await jo.Client.PostAsync($"api/staff-invites/{first}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.NotFound, "the old link is dead");
    }

    [Fact]
    public async Task The_invite_page_is_open_to_anybody_and_shows_nothing_of_the_plan()
    {
        string token = await InviteAsync("jo.park@example.com");

        JsonElement page = await _f.ClientWith(null).GetFromJsonAsync<JsonElement>($"api/staff-invites/{token}");

        page.GetProperty("sideName").GetString().Should().Be("Task Force Raven");
        page.GetProperty("email").GetString().Should().Be("jo.park@example.com");

        string raw = page.GetRawText().ToLowerInvariant();
        foreach (string leak in new[] { "platoon", "squad", "roster", "briefing", "token" })
            raw.Should().NotContain(leak, $"whoever holds this link has not accepted, so they must not see {leak}");
    }

    [Fact]
    public async Task A_stranger_cannot_invite_anybody()
    {
        Person stranger = await _f.PersonAsync();
        await _f.ConfirmEmailAsync(stranger.Client, stranger.Email);

        HttpResponseMessage res = await stranger.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/staff/invites", new { email = "x@example.com" });

        res.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden);

        int invites = await _f.DbAsync(async db =>
            await db.StaffInvites.CountAsync(i => i.FactionPlanId == _planId));
        invites.Should().Be(0);
    }

    [Fact]
    public async Task Inviting_somebody_who_already_leads_says_so()
    {
        HttpResponseMessage res = await _owner.Client.PostAsJsonAsync(
            $"api/plans/{_planId}/staff/invites", new { email = _owner.Email });

        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.Content.ReadAsStringAsync()).Should().Contain("alreadyStaff");
    }
}
