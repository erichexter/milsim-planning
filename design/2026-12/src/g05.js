// @page 07 · Send to Tracking (handoff)
// G05 Game day: who is in. "Signed in" and "Phone ready" exist in Tracking's roster (signedUp, checkedIn/keyIssuedAt).
// Path A: the gate belongs to the event, not to Raven, so there is no gate-scan column; Raven staff only see who on Raven is ready.
const b = board("G05 · Game day: who on Raven is ready (from Tracking) — desktop 1440", 0, 1300, 1440, 1000);
pHeader(b);
const items = NAV_ORG.concat([["qr", "Game day"]]);
const c = pSide(b, "Game day", { status: "Live in Tracking", statusKind: "live", sent: true, items });
pTitle(c, "Game day", null);
T(c, 40, 72, "Sat Dec 12 · Raven's game: Live since 09:00 · from Tracking, updated 1 min ago", { size: 14.5, color: W.muted });
wBtn(c, 1152 - 250, 30, "Raven QR for walk-ups", { kind: "ghost", w: 250, icon: "qr" });
const st = [["Signed in to Tracking", "151", W.ok], ["Phone ready", "143", W.ok], ["Not signed in", "13", W.warn]];
st.forEach(([l, v, col], i) => { const k = card(c, 40 + i * 192, 116, 180, 84, { name: "stat: " + l }); kicker(k, 16, 14, l, { size: 10.5 }); T(k, 16, 36, v, { size: 28, weight: 800, color: col }); });
search(c, 616, 116, 320, "Search callsign or name"); filterBtn(c, 948, 116, "All squads", { w: 204 });
tabsRow(c, 616, 164, [["Not signed in", "13"], ["Signed in", "151"], ["All", "164"]], "Not signed in", { w: 536 });
const cols = [["Player", 250], ["Callsign", 120], ["Unit", 230], ["Tracking", 190], ["Phone", 150], ["", 172]];
const M = { t: "⋯", color: W.fg, weight: 700, size: 18 };
const rows = [
  [{ t: "Kai Lund", sub: "Bravo-6", av: "BI", avFill: FX.bluBg, avColor: FX.bluFg }, { t: "BISHOP", mono: true, weight: 700 }, "2nd Plt · 2-1", { t: "No account yet", color: W.warn }, { t: "—", color: W.muted }, M],
  [{ t: "Jo Becker", sub: "Hill Country AS", av: "HA", avFill: FX.bluBg, avColor: FX.bluFg }, { t: "HAWK", mono: true, weight: 700 }, "1st Plt · 1-2", { t: "Not signed in", color: W.warn }, { t: "—", color: W.muted }, M],
  [{ t: "Mia Cruz", sub: "—", av: "JU", avFill: FX.bluBg, avColor: FX.bluFg }, { t: "JUNO", mono: true, weight: 700 }, "1st Plt · 1-3", "Signed in", { t: "Not ready", color: W.warn }, M],
];
table(c, 40, 224, 1112, cols, rows, { rh: 60 });
T(c, 40, 224 + 42 + 3 * 60 + 16, "⋯ = Resend the invite email · Mark not coming · Open in Tracking", { size: 13, color: W.muted });
note(c, 40, 540, 1112, "Gate check-in (tickets, waivers, chrono) is the event's, not Raven's. A gate-scan record in Tracking is deferred to path B.", "info");
return b.name;
