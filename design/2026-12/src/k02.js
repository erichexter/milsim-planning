// @page 09 · Path B: small-field annual event
// K02 Path B event page: everything on one level. Two sides assigned by the organizer or auto-balanced (friends kept
// together), a single-level squad list per side, a one-page briefing, the field map reused, radio optional, the gate.
// Inside it uses the same faction tools as path A; no faction staff structure is required.
const b = board("K02 · Path B: small-field annual event — event page — desktop 1440", 1540, 0, 1440, 960);
pHeader(b, { user: ["DM", "Dee Marsh"] });
const s = G(b, "event sidebar", 0, 56, 248, 904, W.bg); R(s, 247, 0, 1, 904, W.line);
IC(s, "chevLeft", 18, 19, 16, W.muted); T(s, 38, 18, "Cedar Hill Airsoft", { size: 13, weight: 500, color: W.muted });
T(s, 20, 46, "Winter Op 2027", { size: 15.5, weight: 800, color: W.fg, w: 210 }); T(s, 20, 70, "Sat Jan 16 · 10:00–15:00", { size: 12.5, color: W.muted });
chip(s, 20, 100, "Sign-up open", "open", { dot: true });
[["home", "Event", true], ["userPlus", "Sign-up", false], ["users", "Sides and squads", false], ["book", "Briefing (one page)", false], ["map", "Field map", false], ["radio", "Radio (optional)", false], ["qr", "Gate", false]].forEach(([ic, t, on], i) => { const r = G(s, "nav: " + t, 12, 140 + i * 42, 224, 38, on ? W.panel : null, { r: 8, stroke: on ? W.line : null });
  if (on) R(r, 0, 9, 3, 20, W.accent, { r: 1.5 }); IC(r, ic, 14, 9, 20, on ? W.fg : W.muted); TC(r, 46, 0, 38, t, { size: 14.5, weight: on ? 600 : 500, color: on ? W.fg : W.muted }); });
const c = G(b, "content", 248, 56, 1192, 904, W.bg);
chip(c, 40, 24, "Path B · small-field annual event", "muted");
T(c, 40, 52, "Winter Op 2027", { size: 26, weight: 700, color: W.fg });
T(c, 40, 90, "Copied from Winter Op 2026 · Cedar Hill map and rules · 2 sides", { size: 14.5, color: W.muted });
wBtn(c, 1152 - 190, 48, "Copy sign-up link", { kind: "ghost", w: 190, icon: "link" });
const st = [["Signed up", "96", "of 120 places"], ["Walk-ups expected", "~20", "last year: 18"], ["Days to go", "42", "Sat Jan 16"]];
st.forEach(([l, v, sub], i) => { const k = card(c, 40 + i * 376, 132, 360, 104, { name: "stat: " + l }); kicker(k, 20, 16, l); T(k, 20, 36, v, { size: 28, weight: 800, color: W.fg }); T(k, 20, 74, sub, { size: 13, color: W.muted }); });
const sd = card(c, 40, 256, 1112, 300, { name: "sides" });
cardHead(sd, "Sides", { sub: "You assign sides; players only say who they want to play with." });
wBtn(sd, 1112 - 20 - 180, 18, "Auto-balance", { kind: "ghost", w: 180, icon: "swap" });
[["Blue", FX.blu, 48, ["Alpha 8", "Bravo 8", "Charlie 8", "Delta 8", "Echo 8", "Foxtrot 8"]], ["Red", FX.red, 48, ["Alpha 8", "Bravo 8", "Charlie 8", "Delta 8", "Echo 8", "Foxtrot 8"]]].forEach(([n, col, cnt, sq], i) => { const x = 20 + i * 546;
  R(sd, x, 92, 5, 26, col, { r: 2.5 }); T(sd, x + 16, 94, n + " · " + cnt + " players", { size: 16, weight: 700, color: W.fg });
  sq.forEach((q, j) => { const g = G(sd, "squad: " + n + " " + q, x + (j % 3) * 176, 136 + Math.floor(j / 3) * 52, 164, 42, W.ink, { r: 8, stroke: W.line }); TC(g, 14, 0, 42, q, { size: 13.5, color: W.fg, font: MONO }); }); });
T(sd, 20, 256, "Friends who asked to play together stay in one squad. 4 pairs moved to keep them together.", { size: 13, color: W.muted, w: 1060 });
const nx = [["book", "Briefing", "One page · last year's text, dates updated · not published", "Edit"], ["map", "Field map", "Cedar Hill AO and 6 points, reused · tile test passed", "Open"], ["radio", "Radio", "Optional · not set", "Add"], ["play", "Send to Tracking", "Two games, Blue and Red, the evening before", "Review"]];
nx.forEach(([ic, t, s2, a], i) => { const k = card(c, 40 + (i % 2) * 564, 576 + Math.floor(i / 2) * 84, 548, 72, { name: "row: " + t });
  iconTile(k, 16, 16, ic, W.fg, W.ink, 40); T(k, 72, 14, t, { size: 15, weight: 600, color: W.fg }); T(k, 72, 38, s2, { size: 13, color: W.muted, w: 400 }); rlink(k, 528, 26, a); });
return b.name;
