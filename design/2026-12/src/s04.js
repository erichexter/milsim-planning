// @page 08 · Settings + states
// S04 Faction settings › Danger zone (M14): withdraw Raven from the event, or delete the plan. After sending, Raven's
// game is ended (POST /events/{id}/end), never deleted. Cancelling the event itself is not Raven's.
const b = board("S04 · Danger zone: withdraw or delete Raven's plan — desktop 1440", 6160, 0, 1440, 1000);
pHeader(b);
const c = pSide(b, "Faction settings", { status: "In Tracking · Sat 09:00", statusKind: "ready", sent: true });
pTitle(c, "Faction settings", null);
tabsRow(c, 40, 80, ["General", "Staff", "Visibility", "Danger zone"], "Danger zone", { w: 1112 });
const k = card(c, 40, 140, 760, 330, { name: "withdraw", stroke: "#5A2A26" });
T(k, 24, 20, "Withdraw Raven from OP: KESTREL RIDGE", { size: 17, weight: 700, color: W.err });
T(k, 24, 50, "Raven is in BLUFOR Tracking. Withdrawing:", { size: 14, color: W.fg });
["Emails Raven's 164 players and co-leaders (you edit the message)", "Posts the order “Raven is withdrawn” in Raven's game", "Ends Raven's game in Tracking. This cannot be undone; nothing is deleted", "Closes Raven's link and waitlist"].forEach((l, i) => { IC(k, "check", 24, 82 + i * 30, 16, W.muted, 2.4); T(k, 50, 80 + i * 30, l, { size: 13.5, color: W.fg, w: 680 }); });
T(k, 24, 210, "Tickets are not refunded here: that is the event's. If the event is cancelled, withdraw Raven here.", { size: 13, color: W.muted, w: 712, lh: 1.45 });
wBtn(k, 24, 266, "Withdraw Raven…", { kind: "danger", w: 180 }); T(k, 220, 276, "You type the side name to confirm.", { size: 13, color: W.muted });
const f = card(c, 40, 486, 760, 170, { name: "delete plan" });
T(f, 24, 20, "Delete Raven's plan", { size: 17, weight: 700, color: W.fg });
wBtn(f, 24, 56, "Delete plan…", { kind: "danger", w: 150, h: 36, disabled: true });
T(f, 24, 106, "Only before sending to Tracking and with no players left. Move or remove the 164 players first, or withdraw instead.", { size: 13.5, color: W.muted, w: 712, lh: 1.5 });
return b.name;
