// @page 07 · Send to Tracking (handoff)
// G05 Game day: who is in. "Signed in" and "Phone ready" exist in Tracking's roster (signedUp, checkedIn/keyIssuedAt).
// "Gate scan" does not exist yet (M8): it is NEW TRACKING WORK; until then the column is hidden. Data comes from Tracking.
const b = board("G05 · Game day: who is in (from Tracking) — desktop 1440", 0, 1300, 1440, 1000);
pHeader(b);
const items = NAV_ORG.concat([["qr", "Game day"]]);
const c = pSide(b, "Game day", { status: "Live in Tracking", statusKind: "live", sent: true, items });
pTitle(c, "Game day", null);
T(c, 40, 72, "Sat Dec 12 · Tracking: Live since 09:00 · from Tracking, updated 1 min ago", { size: 14.5, color: W.muted });
wBtn(c, 1152 - 250, 30, "Gate QR (opens Tracking)", { kind: "ghost", w: 250, icon: "qr" });
const st = [["Signed in to Tracking", "283", W.ok], ["Phone ready", "268", W.ok], ["Not signed in", "29", W.warn]];
st.forEach(([l, v, col], i) => { const k = card(c, 40 + i * 192, 116, 180, 84, { name: "stat: " + l }); kicker(k, 16, 14, l, { size: 10.5 }); T(k, 16, 36, v, { size: 28, weight: 800, color: col }); });
search(c, 616, 116, 320, "Search callsign or name"); filterBtn(c, 948, 116, "All squads", { w: 204 });
tabsRow(c, 616, 164, [["Not signed in", "29"], ["Signed in", "283"], ["All", "312"]], "Not signed in", { w: 536 });
const cols = [["Player", 250], ["Callsign", 120], ["Side · unit", 230], ["Tracking", 190], ["Phone", 150], ["", 172]];
const M = { t: "⋯", color: W.fg, weight: 700, size: 18 };
const rows = [
  [{ t: "Pat O'Neil", sub: "Lone Star Tactical", av: "MO", avFill: FX.redBg, avColor: FX.redFg }, { t: "MOOSE", mono: true, weight: 700 }, "Red Cell · 2nd Plt · 2-1", { t: "No account yet", color: W.warn }, { t: "—", color: W.muted }, M],
  [{ t: "Jo Becker", sub: "Hill Country AS", av: "HA", avFill: FX.bluBg, avColor: FX.bluFg }, { t: "HAWK", mono: true, weight: 700 }, "Raven · 1st Plt · 1-2", { t: "Not signed in", color: W.warn }, { t: "—", color: W.muted }, M],
  [{ t: "Kim Vo", sub: "—", av: "SP", avFill: FX.redBg, avColor: FX.redFg }, { t: "SPARROW", mono: true, weight: 700 }, "Raven · 1st Plt · 1-3", "Signed in", { t: "Not ready", color: W.warn }, M],
];
table(c, 40, 224, 1112, cols, rows, { rh: 60 });
T(c, 40, 224 + 42 + 3 * 60 + 16, "⋯ = Resend the invite email · Mark no-show · Open in Tracking", { size: 13, color: W.muted });
const gs = card(c, 40, 540, 1112, 92, { name: "gate scan (proposed)", fill: W.ink });
T(gs, 20, 16, "At the gate", { size: 15, weight: 700, color: W.fg }); newWork(gs, 130, 17);
T(gs, 20, 44, "A gate-scan record in Tracking (scan on game day, also for players who signed in the night before) would add an “At the gate” column here.", { size: 13.5, color: W.muted, w: 1060, lh: 1.45 });
return b.name;
