// @page 04 · Faction workspace
// R02 Roster, empty (new event): the three ways players arrive.
const b = board("R02 · Roster, empty — desktop 1440", 1540, 1200, 1440, 900);
pHeader(b);
const c = pSide(b, "Roster", { status: "New plan", statusKind: "draft", items: NAV_FACTION.map(([i, t]) => [i, t]) });
pTitle(c, "Roster", "No players on Raven yet. Players reach Raven's roster in one of three ways; you can use all three.");
const opts = [
  ["upload", "Import a CSV", "From your own roster, a spreadsheet or a Discord form: name, email, callsign, club. You match the columns first.", "Import CSV", "primary", W.accent, "#18213A"],
  ["link", "Open Raven's link", "Share Raven's link in your Discord. Players make or use their BLUFOR account and join Raven with a callsign.", "Set up the link", "ghost", W.ok, "#142A20"],
  ["userPlus", "Add players one by one", "For staff, marshals and late additions. They get an invite email.", "Add player", "ghost", W.warn, "#2B2414"],
];
opts.forEach(([ic, t, s, btn, kind, col, bg], i) => { const k = card(c, 40 + i * 376, 140, 360, 300, { name: "option: " + t });
  iconTile(k, 24, 24, ic, col, bg, 48); T(k, 24, 92, t, { size: 18, weight: 700, color: W.fg }); T(k, 24, 124, s, { size: 14, color: W.muted, w: 312, lh: 1.5 });
  wBtn(k, 24, 236, btn, { kind, w: tw(btn, 15, 600) + 40 }); });
T(c, 40, 470, "Need a template?", { size: 14, color: W.muted }); link(c, 160, 470, "Download the CSV template (name, email, callsign, club)");
return b.name;
