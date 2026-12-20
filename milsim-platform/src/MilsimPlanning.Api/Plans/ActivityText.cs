namespace MilsimPlanning.Api.Plans;

/// <summary>
/// Turns an activity row (machine action + detail + actor) into one plain line for E01's "Recent
/// activity" panel (#1009). Rendered on the server so the web UI and an AI assistant read the log the
/// same way.
///
/// <para>Every known action has a template. An unknown action is never dropped and never shown as a
/// machine name: it falls back to the actor plus a humanised code, so a new action added elsewhere
/// still reads as a sentence until someone gives it a template.</para>
/// </summary>
public static class ActivityText
{
    /// <summary>The actor's first name, or "A leader" when the account is gone or nameless.</summary>
    private static string Who(string? actor)
    {
        string name = (actor ?? "").Trim();
        if (name.Length == 0) return "A leader";
        int space = name.IndexOf(' ');
        return space > 0 ? name[..space] : name;
    }

    public static string Render(string action, string? detail, string? actor)
    {
        string who = Who(actor);
        string d = (detail ?? "").Trim();
        return action switch
        {
            "plan.created" => $"{who} started the plan",
            "plan.updated" => $"{who} edited the event facts",
            "plan.copied" => $"{who} copied this plan from a past one",
            "plan.withdrawn" => $"{who} withdrew the side and ended its Tracking game",
            // The detail is the "Was / Now" text the announcement draft (#1034) reuses; one line here.
            "plan.datesMoved" => $"{who} moved the event dates",

            "roster.imported" => $"{who} imported players ({d})",
            "send.trackingRunners" => $"{who} set who runs BLUFOR Tracking on this side: {d}",
            "send.trackerMarked" => $"{who} {d}",
            "roster.placeReopened" => $"{who} reopened a place for {d}",

            /* NO ADDRESS in these four lines. A squad leader reads this feed (E01), and the detail
             * of an invite is the invitee's email (#1226, M5). Staff still read the address in the
             * activity log itself (ActivityService). Old rows are covered too, because this
             * renders on read. */
            "staff.invite" => $"{who} asked someone to co-lead",
            "staff.inviteRevoked" => $"{who} withdrew an invitation to co-lead",
            "staff.inviteAccepted" => "An invitee accepted the invitation to co-lead",
            "staff.inviteDeclined" => "An invitee declined the invitation to co-lead",
            "staff.removed" => $"{who} removed a co-leader",
            "staff.ownershipTransferred" => $"{who} handed the side to a co-leader",
            "staff.takeoverRequested" => "A co-leader asked to take the side over",
            "staff.takeoverDeclined" => $"{who} kept the side",
            "staff.takeoverWithdrawn" => "A co-leader withdrew the takeover request",
            "staff.takeoverCompleted" => "A co-leader took the side over",

            "changeRequest.submitted" => $"{d} asked for a squad change",
            "changeRequest.cancelled" => $"The change request from {d} was cancelled",
            "changeRequest.approved" => $"{who} approved a change: {d}",
            "changeRequest.denied" => $"{who} denied the change request from {d}",
            "changeDecision.emailed" => $"{who} emailed a decision: {d}",

            "platoon.created" => $"{who} added platoon {d}",
            "squad.created" => $"{who} added squad {d}",
            "player.roleSet" => $"{who} set a role: {d}",
            "player.assigned" => $"{who} moved {d}",
            "players.bulkAssigned" => $"{who} moved {d}",

            "briefing.sectionCreated" => $"{who} published Briefing › {d}",
            "briefing.sectionUpdated" => $"{who} edited Briefing › {d}",
            "briefing.sectionDeleted" => $"{who} removed Briefing › {d}",
            "briefing.reordered" => $"{who} reordered the briefing",
            "briefing.attachmentAdded" => $"{who} attached {d} to the briefing",

            "map.linkAdded" => $"{who} added a map link: {d}",
            "map.fileStarted" => $"{who} started uploading a map: {d}",
            "map.fileAdded" => $"{who} added a map: {d}",
            "map.deleted" => $"{who} removed a map: {d}",

            "announcement.sent" => $"{who} sent an announcement: {d}",

            "send.tokenMade" => $"{who} let BLUFOR Planning send to Tracking for them ({d})",
            "send.tokenRevoked" => $"{who}'s Tracking access for sending was removed ({d})",

            _ => d.Length > 0 ? $"{who} {Humanise(action)}: {d}" : $"{who} {Humanise(action)}",
        };
    }

    /// <summary>A lucide icon name for the row's leading glyph, grouped by the action's area.</summary>
    public static string Icon(string action)
    {
        string area = action.Split('.', 2)[0];
        return area switch
        {
            "plan" => "flag",
            "roster" => "users",
            "staff" => "user-plus",
            "changeRequest" or "changeDecision" => "git-pull-request",
            "platoon" or "squad" or "player" or "players" => "layers",
            "briefing" => "book-open",
            "map" => "map",
            "announcement" => "mail",
            "send" => "send",
            _ => "activity",
        };
    }

    /// <summary>"staff.inviteRevoked" -> "invite revoked", for an action with no template yet.</summary>
    private static string Humanise(string action)
    {
        string tail = action.Contains('.') ? action[(action.IndexOf('.') + 1)..] : action;
        var sb = new System.Text.StringBuilder();
        foreach (char ch in tail)
        {
            if (char.IsUpper(ch)) sb.Append(' ').Append(char.ToLowerInvariant(ch));
            else sb.Append(ch);
        }
        return sb.ToString().Trim();
    }
}
