// @page 04 · Event workspace
// R02 Roster, empty (new event): the three ways players arrive.
const b = board("R02 · Roster, empty — desktop 1440", 1540, 1200, 1440, 900);
pHeader(b);
const c = pSide(b, "Roster", { status: "Draft", statusKind: "draft", items: NAV_ORG.map(([i, t]) => [i, t]) });
pTitle(c, "Roster", "No players yet. Players reach the roster in one of three ways; you can use all three.");
const opts = [
  ["upload", "Import a CSV", "From your ticket site or a spreadsheet: name, email, callsign, team. You match the columns before anything is saved.", "Import CSV", "primary", W.accent, "#18213A"],
  ["link", "Open sign-up", "Share one public link. Players make or use their BLUFOR account, pick a side and fill in callsign and team.", "Set up sign-up", "ghost", W.ok, "#142A20"],
  ["userPlus", "Add players one by one", "For staff, marshals and late additions. They get an invite email.", "Add player", "ghost", W.warn, "#2B2414"],
];
opts.forEach(([ic, t, s, btn, kind, col, bg], i) => { const k = card(c, 40 + i * 376, 140, 360, 300, { name: "option: " + t });
  iconTile(k, 24, 24, ic, col, bg, 48); T(k, 24, 92, t, { size: 18, weight: 700, color: W.fg }); T(k, 24, 124, s, { size: 14, color: W.muted, w: 312, lh: 1.5 });
  wBtn(k, 24, 236, btn, { kind, w: tw(btn, 15, 600) + 40 }); });
T(c, 40, 470, "Need a template?", { size: 14, color: W.muted }); link(c, 160, 470, "Download the CSV template (name, email, callsign, team)");
return b.name;
