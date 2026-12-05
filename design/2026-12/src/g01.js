// @page 07 · Send to Tracking (handoff)
// G01 Send Raven to Tracking, step 1: check + exactly what Raven's game gets. Each faction leader sends their own side's
// game (path A). Required items block (map pack check, unique callsigns, join-code size); recommended items warn.
const b = board("G01 · Send Raven to Tracking: check and preview — desktop 1440", 0, 0, 1440, 1200);
pHeader(b);
const c = pSide(b, "Go live");
pTitle(c, "Send Raven to BLUFOR Tracking", null);
T(c, 40, 72, "Creates Raven's game in BLUFOR Tracking from this plan. Only Raven is sent. Players play there, also without signal.", { size: 14.5, color: W.muted, w: 1080 });
const L = card(c, 40, 116, 520, 1004, { name: "check" });
T(L, 24, 20, "Check", { size: 17, weight: 700, color: W.fg });
kicker(L, 24, 56, "Required");
const req = [["AO boundary", "Drawn by you · 2.4 km²"], ["Faction leader", "BARON (you); co-leader ATLAS"], ["Game start and end", "Sat Dec 12 09:00 – Sun Dec 13 13:00, Central"],
  ["Base layer tile test", "Loaded at zoom 13 and 18 today, 17:58"], ["Map pack within Tracking limits", PACK.tiles + " (warn 12,000 · refuse 40,000) · zoom 13–18"],
  ["Callsigns unique on Raven", "164 checked · 0 duplicates"], ["Join code fits Tracking's limit", "181 uses (roster + 10%, max 300)"]];
req.forEach(([t, s], i) => { const ry = 80 + i * 50; IC(L, "check", 24, ry + 2, 18, W.ok, 2.4); T(L, 54, ry, t, { size: 14.5, weight: 600, color: W.fg }); T(L, 54, ry + 21, s, { size: 13, color: W.muted, w: 440 }); });
kicker(L, 24, 440, "Recommended");
const rec = [["26 players not in a squad", "They join Raven's game without a unit. You or ATLAS can place them in Tracking.", "warn", "Assign"],
  ["2 units have no leader", "2nd Platoon “Anvil” and squad 2-2 Arrow.", "warn", "Fix"],
  ["FRS 3 is used by two Raven nets", "Anvil and Spear.", "warn", "Fix"],
  ["7 players have no BLUFOR account", "Tracking emails them; they make an account with that email.", "info", "See who"]];
rec.forEach(([t, s, st, a], i) => { const ry = 466 + i * 70; IC(L, st === "info" ? "info" : "warn", 24, ry + 2, 18, st === "info" ? "#7FA6FF" : W.warn, 2.2);
  T(L, 54, ry, t, { size: 14.5, weight: 600, color: W.fg, w: 360 }); T(L, 54, ry + 21, s, { size: 13, color: W.muted, w: 380, lh: 1.4 }); rlink(L, 496, ry, a); });
hr(L, 24, 822, 472);
T(L, 24, 838, "When", { size: 15, weight: 700, color: W.fg });
radio(L, 24, 868, false); T(L, 56, 868, "Now", { size: 14.5, color: W.fg });
radio(L, 24, 900, true); T(L, 56, 900, "Fri Dec 11, 18:00 (the evening before)", { size: 14.5, color: W.fg });
wBtn(L, 24, 936, "Continue", { w: 472, h: 46 });
const P = card(c, 576, 116, 576, 1004, { name: "what Tracking gets" });
T(P, 24, 20, "What Raven's game in BLUFOR Tracking gets", { size: 17, weight: 700, color: W.fg });
const map = [["flag", "1 game: OP: KESTREL RIDGE · Raven", "Owned by you. Only Raven: the opponent is not in it and needs nothing from BLUFOR.", false],
  ["clock", "Start time", "Sat Dec 12, 09:00. End time and time zone stay in Planning.", "END TIME + TIME ZONE: NEW TRACKING WORK"],
  ["shield", "Raven staff", "You as owner and Faction leader; ATLAS as Faction leader.", false],
  ["layers", "Units and roster", "Raven's platoons and squads; 164 players with callsign, unit and role.", false],
  ["map", "Map", "Raven's AO, base map, points and zones.", false],
  ["book", "Event briefing", "Raven's sections marked “In Tracking”, Raven's radio nets and files; read-only and offline.", "NEW TRACKING WORK"],
  ["list", "First order", "“Download the event map before you drive out.” Plain order, sent after everything else.", false],
  ["qr", "Invites and join link", "Tracking's invite email to every Raven player (no code). One Raven link for walk-ups, until Sun Dec 13, 09:00.", false]];
map.forEach(([ic, t, s, nw], i) => { const ry = 62 + i * 92; iconTile(P, 24, ry, ic, W.fg, W.ink, 40); T(P, 80, ry, t, { size: 14.5, weight: 700, color: W.fg }); T(P, 80, ry + 21, s, { size: 13.5, color: W.muted, w: 470, lh: 1.45 }); if (nw) newWork(P, 80, ry + 64, nw); });
const nf = G(P, "stays in Planning", 24, 62 + 8 * 92 + 4, 528, 112, W.ink, { r: 10 });
kicker(nf, 16, 14, "Stays in Planning");
T(nf, 16, 38, "Emails, emergency contacts, ticket numbers, join answers, change requests, announcements, files not marked for Tracking.", { size: 13.5, color: W.muted, w: 496, lh: 1.5 });
return b.name;
