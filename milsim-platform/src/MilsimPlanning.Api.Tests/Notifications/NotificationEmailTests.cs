using FluentAssertions;
using MilsimPlanning.Api.Notifications;

namespace MilsimPlanning.Api.Tests.Notifications;

/// <summary>
/// The worker's email builders. The old BuildBlastHtml put the leader's subject and body into the HTML
/// as typed; every piece of user text must now be encoded, and the subject header must stay one line.
/// </summary>
public class NotificationEmailTests
{
    [Fact]
    public void An_announcement_encodes_subject_and_body()
    {
        var job = new BlastNotificationJob(Guid.NewGuid(), Guid.NewGuid(), "Raven & <Co>", "<h1>Hi</h1>", "<script>x()</script>\nline 2", ["p@test.com"]);
        var mail = NotificationWorker.BuildBlast("p@test.com", job);

        mail.To.Should().Be("p@test.com");
        mail.Html.Should().NotContain("<script>").And.NotContain("<h1>Hi");
        mail.Html.Should().Contain("&lt;h1&gt;Hi&lt;/h1&gt;").And.Contain("&lt;script&gt;x()&lt;/script&gt;<br>line 2").And.Contain("Raven &amp; &lt;Co&gt;");
        mail.Text.Should().Contain("<script>x()</script>", "the plain-text part is plain text");
    }

    [Fact]
    public void A_decision_email_encodes_names_and_notes()
    {
        var job = new RosterChangeDecisionJob("p@test.com", "Alpha <One>", "Operation Dawn", "approved", "Move to <recon>", "Approved after review");
        var mail = NotificationWorker.BuildRosterDecision(job);

        mail.Subject.Should().Be("Roster change request approved");
        mail.Html.Should().Contain("Alpha &lt;One&gt;").And.Contain("Move to &lt;recon&gt;").And.Contain("Leader&#39;s note: Approved after review");
        NotificationWorker.BuildRosterDecision(job with { Decision = "denied", CommanderNote = null })
            .Text.Should().Contain("denied").And.NotContain("note");
    }

    [Fact]
    public void A_squad_change_email_names_both_units()
    {
        var mail = NotificationWorker.BuildSquadChange(new SquadChangeJob("p@test.com", "Dana", "Raven", "1st", "1-1 Viper", "1st", "1-2 <Dagger>"));
        mail.Text.Should().Contain("From: 1-1 Viper, 1st").And.Contain("To: 1-2 <Dagger>, 1st");
        mail.Html.Should().Contain("1-2 &lt;Dagger&gt;");
    }

    [Fact]
    public void A_subject_header_is_one_line_and_bounded()
    {
        NotificationWorker.HeaderSafe("a\r\nBcc: x@evil.test").Should().Be("a  Bcc: x@evil.test");
        NotificationWorker.HeaderSafe(new string('x', 500)).Should().HaveLength(200);
    }
}
