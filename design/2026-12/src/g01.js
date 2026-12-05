// @page 07 · Send to Tracking (handoff)
// G01 Send Raven to Tracking, step 1: check + exactly what Raven's game gets. Each faction leader sends their own side's
// game. Review 2: B2 (roles only for confirmed emails), M5 (a co-leader can send), M10 (what is not sent), M11 (send
// time moves with the date), M13 (send into a game you own), Minor 7 (emails), Minor 19 (label limits), Minor 20.
const b = board("G01 · Send Raven to Tracking: check and preview — desktop 1440", 0, 0, 1440, 1300);
pHeader(b);
const c = pSide(b, "Go live");
pTitle(c, "Send Raven to BLUFOR Tracking", null);
T(c, 40, 72, "Creates Raven's game in BLUFOR Tracking from this plan. Only Raven is sent. Players play there, also without signal.", { size: 14.5, color: W.muted, w: 1080 });
const L = card(c, 40, 116, 520, 1100, { name: "check" });
T(L, 24, 20, "Check", { size: 17, weight: 700, color: W.fg });
kicker(L, 24, 56, "Required");
const req = [["AO boundary", "Drawn by you · 2.4 km²"], ["Game start and end", "Sat Dec 12 09:00 – Sun Dec 13 13:00, Central"],
  ["Co-leaders' emails confirmed", "ATLAS confirmed. Roles go only to confirmed emails."],
  ["Base layer tile test", "Satellite loaded at zoom 13 and 16 today, 17:58"], ["Map pack within Tracking limits", PACK.tiles + " · zoom 13–16 (Satellite packs stop at 16)"],
  ["Callsigns unique and storable", "164 checked · the 2 marked ones were fixed"], ["Names fit Tracking's limits", "Unit labels ≤ 32 characters, points ≤ 120"], ["Walk-up code fits", "Invite code: 181 uses (roster + 10%, max 300)"]];
req.forEach(([t, s], i) => { const ry = 80 + i * 50; IC(L, "check", 24, ry + 2, 18, W.ok, 2.4); T(L, 54, ry, t, { size: 14.5, weight: 600, color: W.fg }); T(L, 54, ry + 21, s, { size: 13, color: W.muted, w: 440 }); });
kicker(L, 24, 490, "Recommended");
const rec = [["26 players not in a squad", "They join without a unit. You or ATLAS place them in Tracking.", "warn", "Assign"],
  ["23 emails not confirmed", "Sent as players with no role until they confirm.", "warn", "Remind"],
  ["17 places not claimed", "Names with no email are not sent.", "warn", "Claims"],
  ["FRS 3 is used by two Raven nets", "Anvil and Spear.", "warn", "Fix"],
  ["7 players have no BLUFOR account yet", "Our email tells them how to make one with that address.", "info", "See who"]];
rec.forEach(([t, s, st, a], i) => { const ry = 516 + i * 62; IC(L, st === "info" ? "info" : "warn", 24, ry + 2, 18, st === "info" ? "#7FA6FF" : W.warn, 2.2);
  T(L, 54, ry, t, { size: 14.5, weight: 600, color: W.fg, w: 360 }); T(L, 54, ry + 21, s, { size: 13, color: W.muted, w: 380, lh: 1.4 }); rlink(L, 496, ry, a); });
hr(L, 24, 834, 472);
T(L, 24, 848, "Send into", { size: 15, weight: 700, color: W.fg });
radio(L, 24, 876, true); T(L, 56, 876, "A new Tracking game", { size: 14.5, color: W.fg });
radio(L, 24, 906, false); T(L, 56, 906, "A Tracking game you own: Raven test game (Nov 30)", { size: 14.5, color: W.fg, w: 420 }); link(L, 56, 928, "Preview the roster merge", { size: 13 });
T(L, 24, 964, "When", { size: 15, weight: 700, color: W.fg });
radio(L, 24, 992, false); T(L, 56, 992, "Now", { size: 14.5, color: W.fg });
radio(L, 120, 992, true); T(L, 152, 992, "The evening before, 18:00 (moves with the date)", { size: 14.5, color: W.fg, w: 344 });
wBtn(L, 24, 1030, "Continue", { w: 472, h: 46 });
T(L, 24, 1080, "Sent with your account. ATLAS, as co-leader, can send too.", { size: 12.5, color: W.muted });
const P = card(c, 576, 116, 576, 1100, { name: "what Tracking gets" });
T(P, 24, 20, "What Raven's game in BLUFOR Tracking gets", { size: 17, weight: 700, color: W.fg });
const map = [["flag", "1 game: OP: KESTREL RIDGE · Raven", "Owned by you. Only Raven: the opponent is not in it and needs nothing from BLUFOR.", false],
  ["clock", "Start time", "Sat Dec 12, 09:00. End time and time zone stay in Planning.", "END TIME + TIME ZONE: NEW TRACKING WORK"],
  ["shield", "Co-leaders", "The sender as owner and Faction leader; ATLAS as Faction leader (email confirmed).", false],
  ["layers", "Units and roster", "Raven's platoons and squads; 164 players with callsign and unit. Leader roles only for confirmed emails.", false],
  ["map", "Map", "Raven's AO, Satellite base layer, points and zones for everyone, a platoon or a squad.", false],
  ["book", "Event briefing", "Raven's sections marked “In Tracking”, Raven's radio nets and files; read-only and offline.", "NEW TRACKING WORK"],
  ["list", "First order", "“Download the event map before you drive out.” Plain order, sent after everything else.", false],
  ["qr", "Emails and walk-up code", "Planning emails each player: app links and how to sign in (resend per player). One invite-kind code for walk-ups, until Sun Dec 13, 09:00.", false]];
map.forEach(([ic, t, s, nw], i) => { const ry = 62 + i * 92; iconTile(P, 24, ry, ic, W.fg, W.ink, 40); T(P, 80, ry, t, { size: 14.5, weight: 700, color: W.fg }); T(P, 80, ry + 21, s, { size: 13.5, color: W.muted, w: 470, lh: 1.45 }); if (nw) newWork(P, 80, ry + 64, nw); });
const nf = G(P, "not sent", 24, 62 + 8 * 92 + 8, 528, 130, W.ink, { r: 10 });
kicker(nf, 16, 14, "Not sent");
T(nf, 16, 38, "Tracking gets each player's email to match their account. Never sent: emergency contacts, ticket numbers, join answers, the trace layer, leaders-only points, co-leaders-only sections, unclaimed places.", { size: 13.5, color: W.muted, w: 496, lh: 1.5 });
return b.name;
