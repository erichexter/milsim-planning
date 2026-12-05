// @page 07 · Go live (handoff to Tracking)
// G05 Check-in on game day: "checked in" = joined the game in Tracking (gate QR or link). Planning shows it live while
// online; the gate itself runs in BLUFOR Tracking (which works offline). Kiosk/QR PRs #738/#742/#743/#747 belong there.
const b = board("G05 · Check-in on game day (from Tracking) — desktop 1440", 0, 1160, 1440, 1000);
pHeader(b);
const c = pSide(b, "Overview", { status: "Live in Tracking", statusKind: "live" });
pTitle(c, "Check-in", null, { crumb: "Overview ›" });
T(c, 40, 92, "Sat Dec 12 · gate opened 06:30 · 188 of 312 at the gate", { size: 14.5, color: W.muted });
wBtn(c, 1152 - 230, 50, "Gate QR (in Tracking)", { kind: "ghost", w: 230, icon: "qr" });
const st = [["At the gate", "188", W.ok], ["Not here yet", "115", W.warn], ["No-show", "9", W.muted]];
st.forEach(([l, v, col], i) => { const k = card(c, 40 + i * 192, 132, 180, 84, { name: "stat: " + l }); kicker(k, 16, 14, l, { size: 10.5 }); T(k, 16, 36, v, { size: 28, weight: 800, color: col }); });
search(c, 616, 132, 320, "Search callsign or name"); filterBtn(c, 948, 132, "All squads", { w: 204 });
tabsRow(c, 616, 180, [["Not here", "115"], ["At the gate", "188"], ["No-show", "9"]], "Not here", { w: 536 });
const cols = [["Player", 260], ["Callsign", 130], ["Unit", 200], ["In Tracking", 170], ["Gate", 160], ["", 192]];
const rows = [
  [{ t: "Pat O'Neil", sub: "Lone Star Tactical", av: "MO", avFill: FX.redBg, avColor: FX.redFg }, { t: "MOOSE", mono: true, weight: 700 }, "Red Cell · not assigned", { t: "No account", color: W.warn }, { chip: ["Not here", "warn"] }, { t: "Resend link · No-show", color: W.accent, weight: 600, size: 13.5 }],
  [{ t: "Jo Becker", sub: "Hill Country AS", av: "HA", avFill: FX.bluBg, avColor: FX.bluFg }, { t: "HAWK", mono: true, weight: 700 }, "1st Plt · 1-2", { t: "Not joined", color: W.warn }, { chip: ["Not here", "warn"] }, { t: "Resend link · No-show", color: W.accent, weight: 600, size: 13.5 }],
  [{ t: "Alex Moreno", sub: "—", av: "RA", avFill: FX.bluBg, avColor: FX.bluFg }, { t: "RANGER", mono: true, weight: 700 }, "1st Plt · 1-2", "Joined Fri 19:04", { chip: ["Not here", "warn"] }, { t: "Call · No-show", color: W.accent, weight: 600, size: 13.5 }],
  [{ t: "Kim Vo", sub: "—", av: "SP", avFill: FX.redBg, avColor: FX.redFg }, { t: "SPARROW", mono: true, weight: 700 }, "Red Cell · 2-3", "Joined Fri 21:40", { chip: ["Not here", "warn"] }, { t: "Call · No-show", color: W.accent, weight: 600, size: 13.5 }],
];
table(c, 40, 240, 1112, cols, rows, { rh: 60 });
note(c, 40, 240 + 42 + 4 * 60 + 20, 1112, "At the gate = the player scanned the gate QR on game day, also if they joined at home the night before (needs a gate-scan record in the Tracking API: open question). No signal at the gate? The scan works in Tracking and this page catches up when the gate phone reconnects; it shows “Last update 07:42” when behind.", "info");
return b.name;
