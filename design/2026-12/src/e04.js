// @page 04 · Event workspace
// E04 Registration: the sign-up link and its state, places per faction, waitlist, approvals, questions.
const b = board("E04 · Registration (sign-up link, places, waitlist) — desktop 1440", 3570, 0, 1440, 1000);
pHeader(b);
const c = pSide(b, "Registration");
pTitle(c, "Registration", null);
T(c, 40, 72, "312 signed up · 0 on the waitlist · closes Thu Dec 10, 23:59", { size: 14.5, color: W.muted });
wBtn(c, 1152 - 170, 30, "Close sign-up", { kind: "ghost", w: 170 });
const lk = card(c, 40, 116, 1112, 132, { name: "sign-up link" });
chip(lk, 24, 22, "Open", "live", { dot: true }); T(lk, 100, 22, "Public sign-up link", { size: 16, weight: 700, color: W.fg });
const lf = G(lk, "link", 24, 60, 640, 44, W.ink, { r: 8, stroke: W.line }); TC(lf, 14, 0, 44, PLAN_URL + "/join/kestrel-ridge", { size: 14, color: W.fg, font: MONO }); IC(lf, "copy", 606, 12, 20, W.accent);
wBtn(lk, 680, 63, "QR for posters", { kind: "ghost", w: 170, icon: "qr" }); wBtn(lk, 862, 63, "Preview", { kind: "ghost", w: 120, icon: "eye" });
T(lk, 1000, 22, "Opened 1,284 times", { size: 13, color: W.muted, w: 90, align: "right" });
const pl = card(c, 40, 264, 548, 320, { name: "places" });
cardHead(pl, "Places", { action: "Edit caps" });
[["Task Force Raven", 164, 200, FX.blu], ["Red Cell", 148, 200, FX.red]].forEach(([n, v, m, col], i) => { const fy = 64 + i * 76; R(pl, 20, fy + 2, 4, 18, col, { r: 2 }); T(pl, 34, fy, n, { size: 15, weight: 700, color: W.fg }); rlink(pl, 528, fy, `${v} / ${m}`, { size: 14, color: W.fg, weight: 600, font: MONO }); bar(pl, 20, fy + 32, 508, v / m, { color: col, h: 8 }); });
T(pl, 20, 230, "Waitlist is on. When a place opens, the first person on that side's waitlist gets an offer for 48 hours, or until sign-up closes or the event is sent to Tracking, whichever is sooner. A cap below the current count closes that side; nobody is removed.", { size: 13.5, color: W.muted, w: 508, lh: 1.5 });
const qa = card(c, 604, 264, 548, 320, { name: "questions" });
cardHead(qa, "Questions on the form", { action: "Edit" });
[["Name and callsign", "Always asked"], ["Club", "Optional"], ["Ticket or order number", "Optional"], ["Field waiver", "Required · links to waiver.pdf"], ["Emergency contact", "Required · organizers only"]].forEach(([q, s], i) => { const ry = 62 + i * 44; T(qa, 20, ry, q, { size: 14.5, color: W.fg }); T(qa, 250, ry, s, { size: 13.5, color: W.muted, w: 278 }); if (i < 4) hr(qa, 20, ry + 32, 508); });
const ap = card(c, 40, 600, 1112, 120, { name: "approval" });
T(ap, 24, 20, "Who gets a place", { size: 16, weight: 700, color: W.fg }); T(ap, 24, 46, "Everyone who signs up, first come, until the cap. Switch to “I approve each sign-up” for invite-only events.", { size: 13.5, color: W.muted, w: 800 });
link(ap, 24, 80, "Change", { size: 13.5 });
note(c, 40, 740, 1112, "Imported players (CSV) and sign-ups are one list: the same email is one player. Sign-ups after sending to Tracking go in with the next Send update.", "info");
return b.name;
