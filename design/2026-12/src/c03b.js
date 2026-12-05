// @page 03 · Home + start a plan
// C03b Names now, emails later (review 2 M1). The usual list is names only: a Facebook event's Going list, a group post's
// comments or a group chat (Discord is one source among several).
// Every name becomes a place to claim. BARON shares one Raven link; players confirm
// their email, then pick their name. A name claim waits for co-leader approval unless the player used their own link.
const b = board("C03b · Names only: places to claim (Facebook list) — desktop 1440", 4620, 2300, 1440, 1000);
pHeader(b);
const c = pSide(b, "Recruiting", { status: "Recruiting", statusKind: "open" });
pTitle(c, "Places to claim", null);
T(c, 40, 72, "64 names from your Facebook event's Going list, no emails · 21 claimed so far, 43 open", { size: 14.5, color: W.muted });
wBtn(c, 1152 - 210, 30, "Copy the Raven link", { w: 210, icon: "link" });
const how = card(c, 40, 116, 1112, 120, { name: "how claiming works" });
T(how, 20, 16, "Names now, emails later", { size: 16, weight: 700, color: W.fg });
T(how, 20, 44, "Share the Raven link in your Facebook group or group text. Each player confirms their own email, picks their name from your list and fills in a callsign. A name picked from the list waits for you or a co-leader; a player who opens their own claim link (you message it to them) is in at once.", { size: 13.5, color: W.muted, w: 1070, lh: 1.5 });
const cols = [["Name on your list", 240], ["From", 170], ["Status", 250], ["Email", 260], ["", 192]];
const rows = [
  ["Sam Patel", "Facebook event", { chip: ["Claimed, approve?", "warn"] }, "sam.p@example.com (confirmed)", { t: "Approve · Not him", color: LINK }],
  ["Rae Lin", "Group text", { chip: ["Claimed by own link", "ok"] }, "rae.lin@example.com (confirmed)", { t: "—", color: W.muted }],
  ["Omar Haddad", "Facebook event", { chip: ["Open", "muted"] }, { t: "—", color: W.muted }, { t: "Copy claim link", color: LINK }],
  ["Tom Reed", "Group post", { chip: ["Open", "muted"] }, { t: "—", color: W.muted }, { t: "Copy claim link", color: LINK }],
];
table(c, 40, 256, 1112, cols, rows, { rh: 56 });
T(c, 40, 256 + 42 + 4 * 56 + 14, "+ 60 more · filter: Open · Claimed · Needs approval", { size: 13, color: W.muted });
note(c, 40, 256 + 42 + 4 * 56 + 50, 1112, "Open places do not go to Tracking. G01 lists them before you send, so you can chase them or remove them.", "info");
return b.name;
