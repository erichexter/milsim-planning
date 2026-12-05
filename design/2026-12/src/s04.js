// @page 08 · Settings + states
// S04 Event settings › Danger zone (M14): cancel the event before and after sending to Tracking (end the games, never
// delete them: POST /events/{id}/end), and remove a faction only when it has no players.
const b = board("S04 · Danger zone: cancel event, remove side — desktop 1440", 6160, 0, 1440, 1000);
pHeader(b);
const c = pSide(b, "Event settings", { status: "In Tracking · Sat 09:00", statusKind: "ready", sent: true });
pTitle(c, "Event settings", null);
tabsRow(c, 40, 80, ["General", "Event staff", "Visibility", "Danger zone"], "Danger zone", { w: 1112 });
const k = card(c, 40, 140, 760, 330, { name: "cancel event", stroke: "#5A2A26" });
T(k, 24, 20, "Cancel the event", { size: 17, weight: 700, color: W.err });
T(k, 24, 50, "The event is in BLUFOR Tracking. Cancelling:", { size: 14, color: W.fg });
["Emails all 312 players and the event staff (you can edit the message)", "Posts the order “Event cancelled” in both Tracking games", "Ends both games in Tracking; nothing is deleted, the record stays", "Closes sign-up and the waitlist"].forEach((l, i) => { IC(k, "check", 24, 82 + i * 30, 16, W.muted, 2.4); T(k, 50, 80 + i * 30, l, { size: 13.5, color: W.fg, w: 680 }); });
T(k, 24, 210, "Before sending to Tracking, cancelling only emails players and closes sign-up.", { size: 13, color: W.muted, w: 712 });
wBtn(k, 24, 256, "Cancel the event…", { kind: "danger", w: 190 }); T(k, 230, 266, "You type the event name to confirm.", { size: 13, color: W.muted });
const f = card(c, 40, 486, 760, 190, { name: "remove a side" });
T(f, 24, 20, "Remove a side", { size: 17, weight: 700, color: W.fg });
wSelect(f, 24, 56, 300, "Red Cell · 148 players");
wBtn(f, 340, 56, "Remove side…", { kind: "danger", w: 150, h: 36, disabled: true });
T(f, 24, 108, "Move or remove the 148 Red Cell players first. A side that is already in Tracking is ended there, not deleted.", { size: 13.5, color: W.muted, w: 712, lh: 1.5 });
return b.name;
