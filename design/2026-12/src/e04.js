// @page 04 · Faction workspace
// E04 Recruiting (Raven): players join a SIDE through the faction leader's link, or come from the leader's own roster
// (CSV or a Discord form export). No tickets here: the event sells them. Cap and waitlist are Raven's own.
const b = board("E04 · Recruiting (Raven link, imports, cap) — desktop 1440", 3570, 0, 1440, 1000);
pHeader(b);
const c = pSide(b, "Recruiting");
pTitle(c, "Recruiting", null);
T(c, 40, 72, "164 on Raven · 0 on Raven's waitlist · link closes Thu Dec 10, 23:59", { size: 14.5, color: W.muted });
wBtn(c, 1152 - 170, 30, "Close the link", { kind: "ghost", w: 170 });
const lk = card(c, 40, 116, 1112, 132, { name: "Raven link" });
chip(lk, 24, 22, "Open", "live", { dot: true }); T(lk, 100, 22, "Raven link", { size: 16, weight: 700, color: W.fg });
const lf = G(lk, "link", 24, 60, 640, 44, W.ink, { r: 8, stroke: CTRL }); TC(lf, 14, 0, 44, PLAN_URL + "/join/raven-kestrel-ridge", { size: 14, color: W.fg, font: MONO }); IC(lf, "copy", 606, 12, 20, LINK);
wBtn(lk, 680, 63, "QR for your Discord", { kind: "ghost", w: 200, icon: "qr" }); wBtn(lk, 892, 63, "Preview", { kind: "ghost", w: 120, icon: "eye" });
T(lk, 900, 22, "Opened 612 times", { size: 13, color: W.muted, w: 188, align: "right" });
const im = card(c, 40, 264, 548, 330, { name: "bring your own roster" });
cardHead(im, "Bring your own roster", { action: "Import" });
[["upload", "CSV from a spreadsheet", "Name, email, callsign, club"], ["users", "Discord or Google form export", "Map the form's columns once; re-import adds new rows"], ["userPlus", "Add one player", "For staff and late additions"]].forEach(([ic, t, s], i) => { const ry = 64 + i * 64;
  iconTile(im, 20, ry, ic, W.fg, W.ink, 40); T(im, 74, ry + 2, t, { size: 14.5, weight: 600, color: W.fg }); T(im, 74, ry + 23, s, { size: 13, color: W.muted, w: 450 }); });
T(im, 20, 270, "Last import: discord-raven-signups.csv · Dec 3 · 41 added, 2 updated", { size: 12.5, color: W.muted, w: 508 });
const pl = card(c, 604, 264, 548, 330, { name: "Raven places" });
cardHead(pl, "Raven places", { action: "Edit cap" });
T(pl, 20, 64, "164 / 200", { size: 28, weight: 800, color: W.fg, font: MONO }); bar(pl, 20, 108, 508, 164 / 200, { color: FX.blu, h: 8 });
T(pl, 20, 130, "Your own cap. Tickets are bought from the event, not here.", { size: 13, color: W.muted, w: 508, lh: 1.45 });
wCheck(pl, 20, 190, true, "Waitlist when Raven is full", { w: 508 });
T(pl, 50, 214, "An offer lasts 48 hours, or until the link closes or Raven is sent to Tracking, whichever is sooner.", { size: 12.5, color: W.muted, w: 470, lh: 1.45 });
wCheck(pl, 20, 262, false, "Raven staff approve each player (invite-only)", { w: 508 });
const qa = card(c, 40, 610, 1112, 200, { name: "questions" });
cardHead(qa, "Questions on Raven's form", { action: "Edit" });
[["Name and callsign", "Always asked"], ["Club", "Optional"], ["Ticket order number", "Optional · from the event's ticket site, for your own check"], ["Emergency contact", "Required · Raven staff only"]].forEach(([q, s], i) => { const ry = 58 + Math.floor(i / 2) * 60, x = 20 + (i % 2) * 556;
  T(qa, x, ry, q, { size: 14.5, color: W.fg }); T(qa, x, ry + 22, s, { size: 13, color: W.muted, w: 520 }); });
note(c, 40, 830, 1112, "Imports and link joins are one list: the same email is one player. Waivers are the event's; add a waiver question only if Raven needs its own.", "info");
return b.name;
