using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MilsimPlanning.Api.Announcements;
using MilsimPlanning.Api.Infrastructure;

namespace MilsimPlanning.Api.Mcp;

public sealed partial class PlanningMcpTools
{
    public const string AnnounceTool = "draft_announcement";

    /// <summary>What a send's confirm token is bound to: the plan, the audience and the exact text.</summary>
    private sealed record AnnounceArgs(Guid PlanId, string Audience, string Subject, string Body);

    /// <summary>
    /// CM1 for an assistant (#1036). A draft by default: it returns the Facebook and group-text copies
    /// and how many people an email would reach, and stores nothing and sends nothing.
    ///
    /// <para><b>SENDING IS THE CONFIRM STEP.</b> An email to the side is the thing #1016 exists for, so
    /// <c>send</c> first returns the preview and a confirm token, and only the second call with the
    /// token sends, through the same <see cref="AnnouncementService"/> as the page, with its audiences,
    /// its rules about who can be emailed, and its daily limits.</para>
    /// </summary>
    [McpServerTool(Name = AnnounceTool, Title = "Draft an announcement", ReadOnly = false, Destructive = false, Idempotent = false)]
    [Description("Drafts an announcement to a side: returns a copy for a Facebook group, a short copy for a group text " +
                 "(with how many SMS parts it costs), and how many people an email would reach. A draft stores and sends " +
                 "nothing. To email it, call with send=true: that call sends nothing and returns a preview and a " +
                 "confirmToken. Show the preview to the person; if they agree, call again with exactly the same arguments, " +
                 "send=true and the confirmToken, within 10 minutes. Audience is everyone (default), leaders, coLeaders or " +
                 "notInSquad. Only people who claimed their place with a BLUFOR account are emailed. Faction leader and " +
                 "co-leaders only; sending needs a token with write access.")]
    public Task<CallToolResult> DraftAnnouncement(
        [Description("The plan's id, from list_my_plans.")] Guid planId,
        [Description("The subject line. At most 200 characters.")] string subject,
        [Description("The message. Plain text.")] string body,
        [Description("everyone (default), leaders, coLeaders or notInSquad.")] string? audience = null,
        [Description("False (default): a draft only. True: email it, after the confirm step.")] bool send = false,
        [Description("The confirmToken from the send=true preview.")] string? confirmToken = null,
        CancellationToken ct = default) =>
        Run(async () =>
        {
            if (send) RequireWrite();
            var announcements = Service<AnnouncementService>();
            string key = AnnouncementService.AudienceKey(audience);
            string s = Problems.Required(subject, "subject", "a subject", 200);
            string b = Problems.Required(body, "body", "a message", 20_000);

            ComposeView compose = await announcements.ComposeAsync(planId, ct);   // staff only, like the page
            AudienceOption chosen = compose.Audiences.Single(a => a.Key == key);
            string link = PlanLink(planId);
            GroupText sms = AnnouncementCopy.GroupTextFor(s, b, link);
            var draft = new
            {
                audience = chosen.Label,
                emailCount = chosen.EmailCount,
                noAccountYet = compose.NoAccountYet,
                facebookCopy = AnnouncementCopy.Facebook(s, b, compose.SideName, link),
                groupText = new { text = sms.Text, segments = sms.Size.Segments, shortened = sms.Shortened, longer = sms.Longer },
            };

            if (!send)
                return new
                {
                    status = "draft",
                    sent = false,
                    draft,
                    message = "Nothing was sent or stored. The person can paste the copies into their group. To email it, call again with send=true.",
                };

            var confirm = Service<McpConfirm>();
            var args = new AnnounceArgs(planId, key, s, b);
            if (string.IsNullOrWhiteSpace(confirmToken))
            {
                ConfirmTicket ticket = await confirm.IssueAsync(AnnounceTool, planId, args, ct);
                return new
                {
                    status = "needsConfirm",
                    sent = false,
                    confirmToken = ticket.ConfirmToken,
                    expiresAt = ticket.ExpiresAt,
                    draft,
                    message = $"Nothing is sent yet. Confirming emails this to {chosen.EmailCount} " +
                              $"{(chosen.EmailCount == 1 ? "person" : "people")} ({chosen.Label}). Show this to the person, then call " +
                              "draft_announcement again with the same arguments, send=true and this confirmToken.",
                };
            }

            await confirm.RedeemAsync(confirmToken, AnnounceTool, planId, args, ct);
            AnnouncementQueued queued = await announcements.SendAsync(planId, new SendAnnouncementRequest(s, b, key), ct);
            return new { status = "sent", sent = true, recipients = queued.RecipientCount, announcementId = queued.BlastId };
        });

    /// <summary>The plan's page, for the copies: the public base when configured, else this request's own origin.</summary>
    private string PlanLink(Guid planId)
    {
        string? configured = Service<IConfiguration>()["Planning:PublicBaseUrl"];
        string root = (configured ?? $"{Http.Request.Scheme}://{Http.Request.Host}{Http.Request.PathBase}").TrimEnd('/');
        return $"{root}/plans/{planId}";
    }
}
