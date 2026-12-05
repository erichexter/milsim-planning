// @page 09 · Path B: small-field annual event
// K00 The field (review 2 M15): Cedar Hill Airsoft owns its map, rules, waiver link and staff. Events are copied from
// here year to year. One owner, transferable; staff can run events. The waiver is a link only: BLUFOR records no
// acceptance and does no under-18 handling (Hex default 5).
const b = board("K00 · Path B: small-field annual event — the field page — desktop 1440", 0, 1100, 1440, 900);
pHeader(b, { user: ["DM", "Dee Marsh"] });
const c = G(b, "content", 0, 56, 1440, 844, W.bg);
const X = 160, Wd = 1120;
T(c, X, 36, "Cedar Hill Airsoft", { size: 28, weight: 700, color: W.fg }); T(c, X, 76, "Bastrop, TX · your field", { size: 14.5, color: W.muted });
wBtn(c, X + Wd - 220, 34, "New event at this field", { w: 220, icon: "plus" });
const mp = card(c, X, 116, 548, 300, { name: "field map" });
cardHead(mp, "Field map", { action: "Edit" });
const m = G(mp, "map", 20, 58, 508, 180, null, { r: 8 }); aerial(m, 0, 0, 508, 180, 17); aoOverlay(m, 0, 0, 508, 180, { cell: 60 });
T(mp, 20, 254, "AO, 6 points, Satellite · reused by every event here", { size: 13, color: W.muted });
const rl = card(c, X + 572, 116, 548, 300, { name: "rules and waiver" });
cardHead(rl, "Rules and waiver", { action: "Edit" });
[["FPS limits", "AEG 400 · DMR 450, 30 m"], ["Eye protection", "Full seal, ANSI Z87.1+"], ["Waiver", "cedarhill.example/waiver (a link; signed at the gate)"]].forEach(([a, v], i) => { T(rl, 20, 64 + i * 56, a, { size: 13, color: W.muted }); T(rl, 20, 84 + i * 56, v, { size: 14.5, color: W.fg, w: 508 }); });
const st = card(c, X, 432, 548, 220, { name: "field staff" });
cardHead(st, "Field staff", { action: "Add" });
[["DM", "Dee Marsh", "Owner"], ["SC", "Sam Cole", "Staff · can run events"]].forEach(([a, n, r], i) => { const ry = 64 + i * 52; ini(st, 20, ry, a, 32); T(st, 64, ry, n, { size: 14, weight: 600, color: W.fg }); T(st, 64, ry + 19, r, { size: 12.5, color: W.muted }); });
link(st, 20, 180, "Transfer ownership", { size: 13.5 });
const ev = card(c, X + 572, 432, 548, 220, { name: "events" });
cardHead(ev, "Events");
[["Winter Op 2027", "Sat Jan 16 · sign-up open · 96 of 120"], ["Winter Op 2026", "Sat Jan 17, 2026 · 104 players · ended"], ["Winter Op 2025", "Sat Jan 18, 2025 · 88 players · ended"]].forEach(([n, d], i) => { const ry = 60 + i * 50; T(ev, 20, ry, n, { size: 14.5, weight: 600, color: W.fg }); T(ev, 20, ry + 20, d, { size: 13, color: W.muted }); });
return b.name;
