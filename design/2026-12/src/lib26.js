// BLUFOR Planning 2026-12 kit. Loaded AFTER lib.js (the BLUFOR 1.0.2 kit, copied verbatim), so every token,
// icon and widget of the BLUFOR family is shared. This file adds what a planning website needs:
// the Planning header with the product switcher, the event workspace sidebar, tables, chips, cards,
// wizard steps, the mobile web chrome and the board layout of this file.

const FILE = "BLUFOR Planning — screens (2026-12)";
const HOST = "blufor.hexception.com";
const PLAN_URL = "blufor.hexception.com/plan";
const EV = { name: "OP: KESTREL RIDGE", date: "Dec 12–13, 2026", where: "Kestrel Ranch, Dripping Springs, TX", cap: 400, reg: 312 };
// Path A story (Hex 2026-12-05): BARON (Chris Tan) plans Task Force Raven ALONE for an outside event he typed in
// (OP: KESTREL RIDGE at Kestrel Ranch). Raven is the BLUFOR side; OPFOR is only a name (nobody there needs BLUFOR).
const SIDE = { name: "Task Force Raven", short: "Raven", leader: "BARON", players: 164, cap: 200, opponent: "OPFOR", event: "Kestrel Ranch Events" };
// Same role labels as BLUFOR Tracking 1.0.3 (server enum -> what people read), plus the Planning-only Organizer.
const ROLES = ["Organizer", "Faction leader", "Platoon leader", "Squad leader", "Player", "Marshal"];
// Faction colors: blue = BLUFOR side, red = OPFOR side (same hues as Tracking map markers).
// M16 (review): faction colors moved off the link blue and the error red; always shown with the faction name.
const FX = { blu: "#2EC4B6", bluBg: "#0F2E2C", bluFg: "#5FD8CC", red: "#FF8A3D", redBg: "#3A2312", redFg: "#FFA266" };
const LIME = "#C6F28A", BRAND_BG = "#141C12", RAISED = "#232733", PH = "#8089A0";
// M16: primary fill darkened so white labels pass 4.5:1 (4.75); links get their own lighter blue (6.1:1 on panel);
// control edges (inputs, selects, checkboxes) get a 3:1 border. Card and divider lines stay W.line (decorative).
W.accent = "#2F6BEB"; W.focus = "#6B9BFF";
const LINK = "#6B9BFF", CTRL = "#636B7E";
// Light variant (Planning only: print and daylight reading). Same hues, re-balanced for contrast >= 4.5:1.
const LIGHT = { bg: "#F5F6F8", panel: "#FFFFFF", line: "#D9DEE7", fg: "#151922", muted: "#5A6375", accent: "#2C63E0",
  err: "#C8372D", ok: "#16855A", warn: "#9A6110", ink: "#EDF0F5", focus: "#2C63E0" };

Object.assign(ICON, {
  mail: "M3 6h18v12H3zM3 6l9 7 9-7",
  edit: "M4 20h4L19 9l-4-4L4 16zM14 6l4 4",
  play: "M7 5l12 7-12 7z",
  radio: "M4 10h16v10H4zM7 10l9-6M8 15h4M16 15h.5",
  grip: "M9 6h.5M15 6h.5M9 12h.5M15 12h.5M9 18h.5M15 18h.5",
  upload: "M12 20V8M7 13l5-5 5 5M4 4h16",
  file: "M6 3h8l4 4v14H6zM14 3v4h4",
  bell: "M6 16V11a6 6 0 0 1 12 0v5l2 2H4zM10 21h4",
  logout: "M15 4h4v16h-4M10 8l-4 4 4 4M6 12h10",
  dots: "M5 12h.5M12 12h.5M19 12h.5",
  x: "M6 6l12 12M18 6L6 18",
  filter: "M4 5h16l-6 8v6l-4-2v-4z",
  star: "M12 3l2.8 5.8 6.2.9-4.5 4.4 1 6.3L12 17.5 6.5 20.4l1-6.3L3 9.7l6.2-.9z",
  shield: "M12 3l8 3v6c0 5-3.5 8-8 9-4.5-1-8-4-8-9V6z",
  link: "M10 14a4 4 0 0 0 5.6 0l3-3a4 4 0 0 0-5.6-5.6l-1 1M14 10a4 4 0 0 0-5.6 0l-3 3a4 4 0 0 0 5.6 5.6l1-1",
  menu: "M4 7h16M4 12h16M4 17h16",
  card: "M3 6h18v12H3zM3 10h18M7 15h4",
  userPlus: "M10 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM2 21c0-4.5 3.5-7 8-7s8 2.5 8 7M19 8v6M16 11h6",
  send: "M4 12l16-8-6 16-3-7z",
  hourglass: "M6 3h12M6 21h12M7 3c0 5 10 5 10 9s-10 4-10 9M17 3c0 5-10 5-10 9s10 4 10 9",
  ban: "M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM5.6 5.6l12.8 12.8",
  phone: "M7 2h10v20H7zM11 18h2",
  move: "M12 3v18M3 12h18M9 6l3-3 3 3M9 18l3 3 3-3M6 9l-3 3 3 3M18 9l3 3-3 3",
  poly: "M5 6l12-2 3 12-11 4z",
  text: "M5 6V4h14v2M12 4v16M9 20h6",
  bold: "M7 4h6a4 4 0 0 1 0 8H7zM7 12h7a4 4 0 0 1 0 8H7z",
  heading: "M6 4v16M18 4v16M6 12h12",
  image: "M3 5h18v14H3zM3 16l5-5 4 4 3-3 6 6M15.5 9a1.5 1.5 0 1 0 .01 0",
  undo: "M9 14L4 9l5-5M4 9h10a6 6 0 0 1 0 12h-3",
  stop: "M6 6h12v12H6z",
  zap: "M13 2L4 14h7l-1 8 9-12h-7z",
  swap: "M7 4L3 8l4 4M3 8h14M17 12l4 4-4 4M21 16H7",
});

// ---- board layout of this file -------------------------------------------------------------------
// Desktop boards are 1440 wide, mobile 390 (mobile web) and the Tracking phone board 402.
function board(name, x, y, w, h, fill) {
  if (penpot.currentFile.name !== FILE) throw new Error("wrong file: " + penpot.currentFile.name);
  return freshBoard(name, x, y, w, h, fill === undefined ? W.bg : fill);
}
const DX = 1540, MX = 490;

// ---- text width estimate (Inter) ---------------------------------------------------------------------
function tw(s, size, weight = 400) { return String(s).length * size * (weight >= 700 ? 0.6 : weight >= 600 ? 0.56 : 0.52); }

// ---- chips / badges ---------------------------------------------------------------------------------
const CHIP = {
  draft: ["#2B2414", W.warn], open: ["#18213A", "#7FA6FF"], live: ["#142A20", W.ok], ready: ["#1A2614", LIME], past: ["#23262F", W.muted],
  err: ["#2E1A1A", W.err], blu: [FX.bluBg, FX.bluFg], red: [FX.redBg, FX.redFg], warn: ["#2B2414", W.warn],
  ok: ["#142A20", W.ok], lime: ["#1A2614", LIME], muted: ["#23262F", W.muted],
};
function chip(p, x, y, label, kind = "open", o = {}) {
  const [bg, fg] = CHIP[kind]; const s = o.size || 11; const tx = Math.round(tw(label.toUpperCase(), s, 700)); const h = o.h || 22;
  const w = o.w || tx + (o.dot ? 32 : 20);
  const g = G(p, `chip/${kind}: ${label}`, x, y, w, h, bg, { r: h / 2 });
  if (o.dot) { E(g, 10, h / 2 - 3, 6, 6, fg); TC(g, 22, 0, h, label.toUpperCase(), { size: s, weight: 700, color: fg, ls: 0.4 }); }
  else TC(g, 0, 0, h, label.toUpperCase(), { size: s, weight: 700, color: fg, w, align: "center", ls: 0.4 });
  return g;
}
function count(p, x, y, n, o = {}) {                      // small number badge (nav, tabs)
  const w = Math.max(22, String(n).length * 7.5 + 12);
  const g = G(p, "count: " + n, x, y, w, 20, o.fill || "#262B38", { r: 10 });
  TC(g, 0, 0, 20, String(n), { size: 11.5, weight: 700, color: o.color || W.muted, w, align: "center" }); return g;
}
function ini(p, x, y, initials, s = 32, o = {}) {        // initials avatar
  const g = G(p, "avatar: " + initials, x, y, s, s, o.fill || "#2A3A22", { r: s / 2 });
  TC(g, 0, 0, s, initials, { size: Math.round(s * 0.38), weight: 700, color: o.color || LIME, w: s, align: "center" }); return g;
}
function bar(p, x, y, w, frac, o = {}) {                   // progress bar
  R(p, x, y, w, o.h || 6, o.track || "#262B38", { r: 3 }); if (frac > 0) R(p, x, y, Math.max(6, w * frac), o.h || 6, o.color || W.accent, { r: 3 });
}
function toggle(p, x, y, on, o = {}) {
  const g = G(p, `switch: ${on ? "on" : "off"}`, x, y, 40, 24, on ? W.accent : "#3A3F4D", { r: 12 }); E(g, on ? 19 : 3, 3, 18, 18, "#FFFFFF"); return g;
}
function radio(p, x, y, on) { E(p, x, y, 20, 20, on ? W.accent : W.panel, { stroke: on ? null : PH, sw: 1.5 }); if (on) E(p, x + 6, y + 6, 8, 8, "#FFFFFF"); }
function hr(p, x, y, w, c) { return R(p, x, y, w, 1, c || W.line); }
function link(p, x, y, label, o = {}) { return T(p, x, y, label, { size: o.size || 14, weight: 600, color: o.color || LINK }); }
// right-aligned link/text ending at x (fixed box, so estimates never shift it)
function rlink(p, xr, y, label, o = {}) { return T(p, xr - 200, y, label, { size: o.size || 14, weight: o.weight || 600, color: o.color || LINK, w: 200, align: "right", font: o.font }); }
function kicker(p, x, y, label, o = {}) { return T(p, x, y, label.toUpperCase(), { size: o.size || 11.5, weight: 700, color: o.color || W.muted, ls: 0.6 }); }
function skel(p, x, y, w, h, o = {}) { return R(p, x, y, w, h, o.fill || "#232733", { r: o.r ?? 6, name: "skeleton" }); }
function card(p, x, y, w, h, o = {}) { return G(p, o.name || "card", x, y, w, h, o.fill || W.panel, { r: o.r ?? 12, stroke: o.stroke || W.line, sw: o.sw || 1, clip: o.clip }); }
function cardHead(c, title, o = {}) {
  T(c, 20, 18, title, { size: o.size || 16, weight: 700, color: W.fg });
  if (o.sub) T(c, 20, 42, o.sub, { size: 13, color: W.muted, w: c.width - 40 - (o.rightW || 0), lh: 1.4 });
  if (o.action) rlink(c, c.width - 20, 20, o.action);
}
function iconTile(p, x, y, icon, col, bg, s = 40) { const g = G(p, "icon tile: " + icon, x, y, s, s, bg, { r: 10 }); IC(g, icon, (s - 20) / 2, (s - 20) / 2, 20, col); return g; }
function textarea(p, x, y, w, h, label, lines, o = {}) {
  const g = G(p, "textarea: " + label, x, y, w, h + (label ? 20 : 0), null, { clip: false });
  if (label) wLabel(g, 0, 0, label);
  const box = G(g, "field", 0, label ? 20 : 0, w, h, W.panel, { r: 8, stroke: o.focus ? W.focus : CTRL, sw: o.focus ? 2 : 1 });
  T(box, 12, 10, lines, { size: 14, color: o.placeholder ? PH : W.fg, w: w - 24, lh: 1.5, font: o.mono ? MONO : FONT });
  return g;
}
function dropzone(p, x, y, w, h, title, sub, o = {}) {
  const g = G(p, "dropzone", x, y, w, h, o.active ? "#18213A" : W.ink, { r: 12 });
  R(g, 0, 0, w, h, null, { r: 12, stroke: o.active ? W.accent : "#3A4050", sw: 1.5, dash: true });
  IC(g, "upload", w / 2 - 14, h / 2 - 44, 28, o.active ? W.accent : W.muted);
  T(g, 0, h / 2 - 6, title, { size: 15, weight: 600, color: W.fg, w, align: "center" });
  T(g, 0, h / 2 + 18, sub, { size: 13, color: W.muted, w, align: "center" });
  return g;
}

// ---- generic table -------------------------------------------------------------------------------
// cols: [[label, width]], rows: arrays of cells. A cell is a string or {t, sub, mono, color, weight, chip:[label,kind], av, check, icon}
function table(p, x, y, w, cols, rows, o = {}) {
  const rh = o.rh || 56, hh = 42;
  const t = G(p, o.name || "table", x, y, w, hh + rows.length * rh, W.panel, { r: 12, stroke: W.line });
  let cx = 0; const xs = cols.map(([_, cw]) => { const v = cx; cx += cw; return v; });
  R(t, 0, 0, w, hh, W.ink, { op: 0.5 });
  cols.forEach(([h], i) => { if (h === "□") { R(t, xs[i] + 18, 12, 18, 18, W.panel, { r: 4, stroke: PH, sw: 1.5 }); } else if (h) kicker(t, xs[i] + 18, 15, h, { size: 11 }); });
  hr(t, 0, hh - 1, w);
  rows.forEach((r, ri) => {
    const ry = hh + ri * rh; const sel = o.sel && o.sel.includes(ri);
    const row = G(t, "row " + (ri + 1), 0, ry, w, rh, sel ? "#18213A" : (o.hl && o.hl.includes(ri) ? "#2A1C1C" : null));
    r.forEach((c, i) => {
      if (c == null || c === "") return; const cw = cols[i][1] - 24; const cx0 = xs[i] + 18;
      if (typeof c === "string") { TC(row, cx0, 0, rh, c, { size: 14, color: W.fg, w: cw }); return; }
      if (c.check !== undefined) { R(row, cx0, rh / 2 - 9, 18, 18, c.check ? W.accent : W.panel, { r: 4, stroke: c.check ? null : PH, sw: 1.5 }); if (c.check) IC(row, "check", cx0 + 2, rh / 2 - 7, 14, "#FFFFFF", 3); return; }
      if (c.chip) { chip(row, cx0, rh / 2 - 11, c.chip[0], c.chip[1], { dot: c.dot }); return; }
      if (c.icon) { IC(row, c.icon, cx0, rh / 2 - 9, 18, c.color || W.muted); if (c.t) TC(row, cx0 + 26, 0, rh, c.t, { size: 14, color: c.color || W.fg }); return; }
      let tx = cx0;
      if (c.av) { ini(row, cx0, rh / 2 - 15, c.av, 30, { fill: c.avFill, color: c.avColor }); tx += 42; }
      if (c.sub) { T(row, tx, rh / 2 - 19, c.t, { size: 14, weight: c.weight || 600, color: c.color || W.fg, font: c.mono ? MONO : FONT, w: cw - (tx - cx0) });
        T(row, tx, rh / 2 + 2, c.sub, { size: 12.5, color: c.subColor || W.muted, font: c.subMono ? MONO : FONT, w: cw - (tx - cx0) }); }
      else TC(row, tx, 0, rh, c.t, { size: c.size || 14, weight: c.weight || 400, color: c.color || W.fg, font: c.mono ? MONO : FONT, w: cw - (tx - cx0) });
    });
    if (ri < rows.length - 1) hr(row, 0, rh - 1, w);
  });
  return t;
}

// ---- Planning web chrome ---------------------------------------------------------------------------
// Product switcher: the same BLUFOR account opens both products. Planning = this site; Tracking = the live app.
function switcher(p, x, y, sel = "Planning", o = {}) {
  const g = G(p, "product switcher (Planning · Tracking)", x, y, 196, 32, W.ink, { r: 16, stroke: W.line });
  [["Planning", 2], ["Tracking", 98]].forEach(([t, sx]) => { const on = t === sel;
    const s = G(g, "product: " + t, sx, 2, 96, 28, on ? RAISED : null, { r: 14, stroke: on ? "#343A49" : null });
    TC(s, 0, 0, 28, t, { size: 13.5, weight: on ? 700 : 500, color: on ? W.fg : W.muted, w: 96, align: "center" }); });
  return g;
}
function pHeader(b, o = {}) {
  const w = b.width; const hd = G(b, "header", 0, 0, w, 56, W.bg); hr(hd, 0, 55, w);
  wedge(hd, 24, 14, 28); T(hd, 62, 17, "BLUFOR", { size: 17, weight: 800, color: W.fg });
  switcher(hd, 146, 12, o.product || "Planning");
  if (o.signedOut) {
    T(hd, w - 300, 19, "Sign in", { size: 15, weight: 600, color: W.fg }); wBtn(hd, w - 200, 10, "Create account", { w: 176, h: 36 });
    return 56;
  }
  const nav = o.nav || (o.product === "Tracking" ? "Events" : "My plans"); let nx = 374;
  for (const t of (o.product === "Tracking" ? ["Events", "Settings", "Docs"] : ["My plans", "Help"])) { const on = t === nav; T(hd, nx, 19, t, { size: 15, weight: on ? 700 : 500, color: on ? W.fg : W.muted }); if (on) R(hd, nx - 2, 53, tw(t, 15, 700) + 4, 3, W.accent, { r: 1.5 }); nx += tw(t, 15, 600) + 36; }
  const [ui, un] = o.user || ["BA", "BARON"]; const cvx = w - 42, nx2 = cvx - 8 - tw(un, 14.5, 600), ax = nx2 - 40;
  IC(hd, "bell", ax - 36, 18, 20, W.muted); if (o.bell) E(hd, ax - 21, 16, 8, 8, W.err);
  ini(hd, ax, 12, ui, 32); T(hd, nx2, 19, un, { size: 14.5, weight: 600, color: W.fg }); IC(hd, "chevDown", cvx, 19, 18, W.muted);
  return 56;
}
// Event workspace sidebar. sel = nav label. role "organizer" | "leader" | "player"
const NAV_FACTION = [["home", "Overview"], ["userPlus", "Recruiting"], ["users", "Roster"], ["inbox", "Change requests", "3"],
  ["layers", "Units"], ["book", "Briefing"], ["map", "Map"], ["radio", "Radio"], ["mail", "Announcements"]];
const NAV_ORG = NAV_FACTION;
function pSide(b, sel, o = {}) {
  const top = 56, H = b.height - top;
  // Faction workspace (path A, the main case): everything below is scoped to ONE side.
  const s = G(b, "faction sidebar", 0, top, 248, H, W.bg); R(s, 247, 0, 1, H, W.line);
  IC(s, "chevLeft", 18, 19, 16, W.muted); T(s, 38, 18, o.back || "My plans", { size: 13, weight: 500, color: W.muted });
  R(s, 20, 48, 5, 40, o.sideColor || FX.blu, { r: 2.5 });
  T(s, 34, 46, o.name || SIDE.name, { size: 15.5, weight: 800, color: W.fg, w: 200 });
  T(s, 34, 70, o.sub || ("BLUFOR · " + EV.name), { size: 12.5, color: W.muted, w: 200 });
  chip(s, 20, 100, o.status || "Recruiting", o.statusKind || "open", { dot: true });
  const items = o.items || NAV_FACTION; let y = 140;
  items.forEach(([ic, t, n]) => { const on = t === sel;
    const r = G(s, "nav: " + t, 12, y, 224, 38, on ? W.panel : null, { r: 8, stroke: on ? W.line : null });
    if (on) R(r, 0, 9, 3, 20, W.accent, { r: 1.5 });
    IC(r, ic, 14, 9, 20, on ? W.fg : W.muted); TC(r, 44, 0, 38, t, { size: 14.5, weight: on ? 700 : 500, color: on ? W.fg : W.muted });
    if (n) count(r, 224 - 12 - Math.max(22, n.length * 7.5 + 12), 9, n, { fill: t === "Change requests" ? "#2B2414" : "#262B38", color: t === "Change requests" ? W.warn : W.muted });
    y += 42; });
  if (o.goLive !== false) {
    hr(s, 20, y + 8, 208);
    const on = sel === "Go live" || sel === "Send to Tracking";
    const gl = G(s, "nav: Go live", 12, y + 20, 224, 40, on ? "#142A20" : null, { r: 8, stroke: on ? "#24563D" : null });
    IC(gl, "play", 14, 10, 20, W.ok); TC(gl, 44, 0, 40, o.sent ? "Tracking" : "Send to Tracking", { size: 14.5, weight: 700, color: W.ok });
    const sl = o.settingsLabel || "Faction settings"; const son = sel === sl;
    const st = G(s, "nav: " + sl, 12, y + 66, 224, 38, son ? W.panel : null, { r: 8, stroke: son ? W.line : null });
    IC(st, "gear", 14, 9, 20, son ? W.fg : W.muted); TC(st, 44, 0, 38, sl, { size: 14.5, weight: son ? 700 : 500, color: son ? W.fg : W.muted });
  }
  return G(b, "content", 248, top, b.width - 248, H, W.bg, { clip: true });
}
// Page title row inside content. Returns y below.
function pTitle(c, title, sub, o = {}) {
  const x = o.x || 40;
  if (o.crumb) T(c, x, 26, o.crumb, { size: 13, color: W.muted });
  const ty = o.crumb ? 46 : 32;
  T(c, x, ty, title, { size: 26, weight: 700, color: W.fg });
  if (sub) T(c, x, ty + 40, sub, { size: 14.5, color: W.muted, w: o.subW || 720, lh: 1.45 });
  return ty + (sub ? 40 + 22 * Math.ceil(tw(sub, 14.5) / (o.subW || 720)) + 18 : 52);
}
function tabsRow(p, x, y, labels, sel, o = {}) {
  const g = G(p, "tabs", x, y, o.w || 800, 40, null); hr(g, 0, 39, o.w || 800);
  let tx = 0; labels.forEach(l => { const [t, n] = Array.isArray(l) ? l : [l]; const on = t === sel; const lw = tw(t, 14.5, 700) + (n ? 38 : 0);
    T(g, tx, 9, t, { size: 14.5, weight: on ? 700 : 500, color: on ? W.fg : W.muted }); if (n) count(g, tx + tw(t, 14.5, 700) + 8, 8, n);
    if (on) R(g, tx, 37, lw, 3, W.accent, { r: 1.5 }); tx += lw + 32; });
  return g;
}
function search(p, x, y, w, ph) { const g = G(p, "search", x, y, w, 38, W.panel, { r: 8, stroke: CTRL }); IC(g, "search", 12, 10, 18, W.muted); TC(g, 40, 0, 38, ph, { size: 14, color: PH }); return g; }
function filterBtn(p, x, y, label, o = {}) { const w = o.w || tw(label, 14, 500) + 58; const g = G(p, "filter: " + label, x, y, w, 38, W.panel, { r: 8, stroke: CTRL }); TC(g, 14, 0, 38, label, { size: 14, color: W.fg }); IC(g, "chevDown", w - 28, 10, 18, W.muted); return g; }
// Wizard steps (horizontal, numbered)
function wizSteps(p, x, y, labels, cur, o = {}) {
  const w = o.w || 900; const sw = w / labels.length;
  labels.forEach((l, i) => { const n = i + 1; const done = n < cur, on = n === cur;
    const cx = x + i * sw; E(p, cx, y, 28, 28, done ? W.ok : on ? W.accent : W.panel, { stroke: done || on ? null : "#3A4050", sw: 1.5 });
    if (done) IC(p, "check", cx + 5, y + 5, 18, "#0F1116", 3); else T(p, cx, y + 5, String(n), { size: 13, weight: 700, color: on ? "#FFFFFF" : W.muted, w: 28, align: "center" });
    T(p, cx + 38, y + 5, l, { size: 14, weight: on ? 700 : 500, color: on || done ? W.fg : W.muted });
    if (i < labels.length - 1) R(p, cx + 38 + tw(l, 14, 600) + 14, y + 13, sw - (38 + tw(l, 14, 600) + 28), 2, done ? W.ok : W.line, { r: 1 }); });
}
// Footer action bar for forms / wizards
function actionBar(p, y, left, right, o = {}) {
  const g = G(p, "action bar", 0, y, p.width, 72, W.bg); hr(g, 0, 0, p.width);
  if (left) wBtn(g, o.x || 40, 17, left, { kind: "ghost", w: tw(left, 15, 600) + 36 });
  let rx = p.width - (o.x || 40);
  right.slice().reverse().forEach(([l, k]) => { const bw = tw(l, 15, 600) + 40; rx -= bw; wBtn(g, rx, 17, l, { kind: k || "primary", w: bw }); rx -= 12; });
  if (o.note) T(g, (o.x || 40) + (left ? tw(left, 15, 600) + 56 : 0), 27, o.note, { size: 13, color: W.muted });
  return g;
}

// ---- mobile web chrome (390) -------------------------------------------------------------------------
function mStatus(b) { // browser status bar (iOS Safari look, short)
  const g = G(b, "status bar", 0, 0, b.width, 44, "#0B0C10"); T(g, 28, 13, "9:41", { size: 15, weight: 600, color: "#FFFFFF" });
  R(g, b.width - 52, 16, 24, 12, null, { r: 3.5, stroke: "#FFFFFF", sw: 1 }); R(g, b.width - 50, 18, 18, 8, "#FFFFFF", { r: 2 });
  for (let i = 0; i < 4; i++) R(g, b.width - 92 + i * 5, 25 - i * 2.5, 3.5, 4 + i * 2.5, "#FFFFFF", { r: 1 });
  return 44;
}
function mUrl(b, url) { // Safari bottom URL bar
  const g = G(b, "browser url bar", 0, b.height - 82, b.width, 82, "#0B0C10"); hr(g, 0, 0, b.width, "#22252E");
  const u = G(g, "url", 16, 10, b.width - 32, 40, "#1E2028", { r: 12 }); IC(u, "lock", 12, 11, 16, W.muted); TC(u, 34, 0, 40, url, { size: 14, color: W.fg });
  R(g, b.width / 2 - 67, 70, 134, 5, "#FFFFFF", { r: 3, name: "home indicator" });
}
function mHeader(b, o = {}) {
  const y = mStatus(b); const g = G(b, "header", 0, y, b.width, 56, W.bg); hr(g, 0, 55, b.width);
  if (o.back) { IC(g, "chevLeft", 12, 16, 24, W.fg); T(g, 42, 9, o.title, { size: 16, weight: 800, color: W.fg, w: b.width - 110 }); if (o.sub) T(g, 42, 30, o.sub, { size: 12, color: W.muted, w: b.width - 110 }); }
  else { wedge(g, 16, 14, 28); T(g, 54, 17, "BLUFOR", { size: 16, weight: 800, color: W.fg }); T(g, 126, 18, o.product || "Planning", { size: 15, color: W.muted }); IC(g, "chevUpDown", 126 + tw(o.product || "Planning", 15) + 6, 18, 16, W.muted); }
  if (o.signedOut) { T(g, b.width - 76, 18, "Sign in", { size: 15, weight: 600, color: LINK }); }
  else { ini(g, b.width - 92, 12, (o.user || ["BA"])[0], 32); const m = G(g, "menu", b.width - 52, 8, 40, 40, null, { r: 8 }); IC(m, "menu", 8, 8, 24, W.fg); }
  return y + 56;
}
function mTabs(b, y, labels, sel) { // horizontally scrolling tab row; overflow is clipped on purpose (it scrolls)
  const g = G(b, "tabs (scroll)", 0, y, b.width, 46, W.bg); hr(g, 0, 45, b.width);
  let tx = 16; labels.forEach(t => { const on = t === sel; const lw = tw(t, 14.5, 600);
    T(g, tx, 13, t, { size: 14.5, weight: on ? 700 : 500, color: on ? W.fg : W.muted }); if (on) R(g, tx, 43, lw, 3, W.accent, { r: 1.5 }); tx += lw + 26; });
  R(g, b.width - 36, 0, 36, 45, W.bg, { op: 0.85, name: "fade (more tabs)" });
  return y + 46;
}
// Player bottom tab bar (mobile web): Home, Briefing, Maps, Roster
function mPlayerTabs(b, sel) {
  const y = b.height - 82 - 60; const g = G(b, "player tab bar", 0, y, b.width, 60, W.bg); hr(g, 0, 0, b.width);
  const tabs = [["home", "Home"], ["book", "Briefing"], ["map", "Map"], ["users", "Roster"]]; const w = b.width / 4;
  tabs.forEach(([ic, t], i) => { const on = t === sel; IC(g, ic, i * w + w / 2 - 11, 9, 22, on ? LINK : W.muted); T(g, i * w, 35, t, { size: 11.5, weight: 600, color: on ? LINK : W.muted, w, align: "center" }); });
}
// Offline banner (Planning is online-only): one line, no offline mode.
function offlineBanner(p, x, y, w) {
  const g = G(p, "offline banner", x, y, w, 40, "#2B2414", { r: 8, stroke: "#5A4520" });
  IC(g, "wifiOff", 12, 10, 20, W.warn); TC(g, 42, 0, 40, "You are offline. Reconnect to keep editing — changes you have not saved are kept on this page.", { size: 13.5, color: W.fg, w: w - 60 });
  return g;
}
function note(p, x, y, w, text, kind, title) { return wNote(p, x, y, w, text, { kind, title }); }
// Board caption (shown under a board on the canvas: not exported because it sits outside the board)
function caption(b, text) { for (const s of penpot.currentPage.root.children.slice()) if (s.name === "_caption: " + b.name) s.remove(); const t = penpot.createText(text); t.fontFamily = FONT; t.fontSize = "18"; t.fills = F("#8B93A5"); t.x = b.x; t.y = b.y + b.height + 16; t.growType = "fixed"; t.resize(b.width, 30); t.growType = "auto-height"; t.name = "_caption: " + b.name; return t; }

// ---- roster sample data + unit widgets ------------------------------------------------------------
const PLAYERS = [
  ["Dana Ruiz", "dana.ruiz@example.com", "VIPER", "Bravo-6", "blu", "1st Plt · 1-1", "Squad leader", "Active"],
  ["Marcus Lee", "m.lee@example.com", "KNOX", "Bravo-6", "blu", "1st Plt · HQ", "Platoon leader", "Active"],
  ["Sam Patel", "sam.p@example.com", "DUKE", "Hill Country AS", "blu", "1st Plt · 1-2", "Squad leader", "Active"],
  ["Jo Becker", "jo.becker@example.com", "HAWK", "Hill Country AS", "blu", "1st Plt · 1-2", "Player", "Invited"],
  ["Alex Moreno", "alex.m@example.com", "RANGER", "—", "blu", "—", "Player", "Active"],
  ["Chris Tan", "ctan@example.com", "BARON", "Hill Country AS", "blu", "Command", "Faction leader", "Active"],
  ["Riley Shaw", "riley.s@example.com", "GHOST", "Lone Star Tactical", "red", "Command", "Faction leader", "Active"],
  ["Pat O'Neil", "pat.oneil@example.com", "MOOSE", "Lone Star Tactical", "red", "—", "Player", "Not invited"],
  ["Kim Vo", "kim.vo@example.com", "SPARROW", "—", "red", "2nd Plt · 2-3", "Player", "Active"],
  ["Lee Grant", "lee.g@example.com", "TANK", "Bravo-6", "blu", "2nd Plt · 2-1", "Player", "Active"],
];
// Raven-only roster rows (path A: a faction workspace never holds OPFOR's players)
const RAVEN = PLAYERS.filter(r => r[4] === "blu").concat([
  ["Jo Park", "jo.park@example.com", "ATLAS", "Hill Country AS", "blu", "Command", "Co-leader", "Active"],
  ["Kai Lund", "kai.lund@example.com", "BISHOP", "Bravo-6", "blu", "—", "Player", "Not invited"],
  ["Mia Cruz", "mia.c@example.com", "JUNO", "—", "blu", "1st Plt · 1-3", "Squad leader", "Active"]]);
const ACCT = { "Active": ["ok", "Confirmed"], "Invited": ["warn", "Not confirmed"], "Not invited": ["muted", "Not emailed yet"] };
// squad card: members [[callsign, name, roleTag]], o: leader, count, cap, drop (dashed drop target), dim
function squadCard(p, x, y, w, name, members, o = {}) {
  const h = 48 + (members.length + (o.more ? 1 : 0)) * 34 + (o.drop ? 40 : 10);
  const g = G(p, "squad: " + name, x, y, w, h, o.drop ? "#18213A" : W.panel, { r: 10, stroke: o.drop ? W.accent : W.line, sw: o.drop ? 2 : 1 });
  T(g, 14, 12, name, { size: 14.5, weight: 700, color: W.fg });
  const full = (o.count ?? members.length) >= (o.cap || 10); const cnt = `${full ? "full · " : ""}${o.count ?? members.length}/${o.cap || 10}`; rlink(g, w - 14, 13, cnt, { size: 13, weight: 600, color: (o.count ?? members.length) >= (o.cap || 10) ? W.warn : W.muted, font: MONO });
  hr(g, 0, 40, w);
  members.forEach(([cs, nm, tag], i) => { const ry = 46 + i * 34;
    if (!o.readOnly) IC(g, "grip", 8, ry + 7, 16, "#4A5060", 3);
    T(g, o.readOnly ? 14 : 28, ry + 7, cs, { size: 13, weight: 700, color: W.fg, font: MONO });
    T(g, (o.readOnly ? 14 : 28) + 96, ry + 7, nm, { size: 13.5, color: W.muted, w: w - 220 });
    if (tag) chip(g, w - 14 - Math.round(tw(tag.toUpperCase(), 10, 700) + 20), ry + 6, tag, "lime", { size: 10, h: 20 }); });
  if (o.more) T(g, o.readOnly ? 14 : 28, 46 + members.length * 34 + 7, `+ ${o.more} more`, { size: 13, color: W.muted });
  if (o.drop) { const dz = G(g, "drop here", 10, h - 40, w - 20, 32, null, { r: 8 }); R(dz, 0, 0, w - 20, 32, null, { r: 8, stroke: W.accent, sw: 1.5, dash: true }); TC(dz, 0, 0, 32, "Drop to add to " + name, { size: 13, weight: 600, color: LINK, w: w - 20, align: "center" }); }
  if (o.dim) g.opacity = 0.5;
  return g;
}
function dragGhost(p, x, y, cs, nm) {   // a player row being dragged
  const g = G(p, "dragging: " + cs, x, y, 250, 40, RAISED, { r: 8, stroke: W.accent, sw: 2 });
  g.shadows = [{ style: "drop-shadow", offsetX: 0, offsetY: 10, blur: 24, spread: 0, color: { color: "#000000", opacity: 0.55 } }];
  IC(g, "grip", 8, 11, 18, W.fg, 3); T(g, 32, 11, cs, { size: 13.5, weight: 700, color: W.fg, font: MONO }); T(g, 120, 11, nm, { size: 13.5, color: W.muted });
  return g;
}

// player-side event nav (desktop sidebar items) and briefing sample
const NAV_PLAYER = [["home", "My assignment"], ["book", "Briefing"], ["map", "Map"], ["users", "Roster"], ["radio", "Radio"]];
// squad/platoon leaders also get the unit structure, view only (H03)
const NAV_LEADER = [["home", "My assignment"], ["book", "Briefing"], ["map", "Map"], ["users", "Roster"], ["layers", "Units"], ["radio", "Radio"]];
// B4 (review): every section has a side. Side-specific plans live only in that side's sections.
const BRIEF = [["Situation", "Everyone on Raven", "pub"], ["Mission (OPORD)", "Everyone on Raven", "edit"], ["Schedule", "Everyone on Raven", "pub"], ["Comms", "Everyone on Raven", "pub"],
  ["SOP", "Everyone on Raven", "pub"], ["What to bring", "Everyone on Raven", "pub"], ["Leaders' annex", "Leaders only", "draft"], ["Field rules", "Pasted from the event's rules", "pub"]];

// Penpot cannot create an empty text shape; skip empty strings instead of failing the whole board.
{ const T0 = T; T = (p, x, y, s, o) => (s === "" || s == null) ? null : T0(p, x, y, s, o); }

// Account settings scaffold (same shape as Tracking web Settings, 1.0.2 W05)
function pSettings(b, sel) {
  pHeader(b);
  const nav = G(b, "settings nav", 0, 56, 260, b.height - 56, W.bg); R(nav, 259, 0, 1, b.height - 56, W.line);
  T(nav, 24, 24, "Settings", { size: 22, weight: 700, color: W.fg });
  [["person", "Account"], ["bell", "Email and notifications"], ["card", "Plan and billing"], ["key", "API tokens"], ["plug", "Connected apps"]].forEach(([ic, t], i) => {
    const on = t === sel; const r = G(nav, "nav: " + t, 12, 70 + i * 44, 236, 38, on ? W.panel : null, { r: 8, stroke: on ? W.line : null });
    IC(r, ic, 12, 9, 20, on ? W.fg : W.muted); TC(r, 42, 0, 38, t, { size: 14.5, weight: on ? 700 : 500, color: on ? W.fg : W.muted }); });
  T(nav, 24, 70 + 5 * 44 + 16, "Shared with BLUFOR Tracking", { size: 12, color: W.muted, w: 212 });
  return G(b, "settings content", 260, 56, b.width - 260, b.height - 56, W.bg);
}

// ---- review fixes (2026-12-05 adversarial review) -------------------------------------------------
// M16: control edges at 3:1 and readable placeholders. These replace the BLUFOR 1.0.2 kit versions
// (same signatures); the kit itself (lib.js) stays a verbatim copy.
function wInput(p, x, y, label, o = {}) {
  const w = o.w || 260, h = o.h || 38;
  const extra = o.hint || o.errText ? 6 + 17 * Math.ceil(String(o.hint || o.errText).length * 6.2 / (w - 4)) : 0;
  const g = G(p, `input: ${label}`, x, y, w, (label ? 20 : 0) + h + extra, null, { clip: false });
  if (label) wLabel(g, 0, 0, label + (o.req ? "  *" : ""));
  const box = G(g, "field", 0, label ? 20 : 0, w, h, W.panel, { r: 8, stroke: o.err ? W.err : o.focus ? W.focus : CTRL, sw: o.err || o.focus ? 2 : 1 });
  const has = o.value != null && o.value !== "";
  TC(box, 12, 0, h, has ? o.value : (o.placeholder || ""), { size: o.size || 14, color: has ? W.fg : PH, font: o.mono ? MONO : FONT });
  if (o.suffix) IC(box, o.suffix, w - 32, (h - 18) / 2, 18, W.muted);
  if (o.errText) { IC(g, "warn", 0, (label ? 20 : 0) + h + 5, 14, W.err); T(g, 20, (label ? 20 : 0) + h + 3, o.errText, { size: 12.5, color: W.err, w: w - 20 }); }
  else if (o.hint) T(g, 0, (label ? 20 : 0) + h + 5, o.hint, { size: 12, color: W.muted, w, lh: 1.4 });
  return g;
}
function wSelect(p, x, y, w, value, o = {}) { const g = G(p, "select: " + value, x, y, w, 36, W.panel, { r: 8, stroke: CTRL }); TC(g, 12, 0, 36, value, { size: 14, color: o.muted ? W.muted : W.fg }); IC(g, "chevDown", w - 28, 9, 18, W.muted); return g; }
function wCheck(p, x, y, on, label, o = {}) {
  const g = G(p, `checkbox: ${on ? "on" : "off"}`, x, y, o.w || 260, o.h || Math.max(20, 19 * Math.ceil(label.length * 7.2 / ((o.w || 260) - 30))), null, { clip: false });
  R(g, 0, 1, 20, 20, on ? W.accent : W.panel, { r: 5, stroke: on ? null : (o.err ? W.err : CTRL), sw: 1.5 });
  if (on) IC(g, "check", 2, 3, 16, "#FFFFFF", 3);
  T(g, 30, 0, label, { size: 13.5, color: o.disabled ? W.muted : W.fg, w: (o.w || 260) - 30, lh: 1.4, weight: o.weight || 400 });
  if (o.disabled) g.opacity = 0.6;
  return g;
}
// Marks anything Tracking does not do today. Used on every board that relies on it (README: "Tracking API additions required").
function newWork(p, x, y, label = "NEW TRACKING WORK") {
  const w = Math.round(tw(label, 10.5, 700) + label.length * 0.6 + 24);
  const g = G(p, "tag: " + label, x, y, w, 20, "#1A2614", { r: 4, stroke: LIME, sw: 1 });
  TC(g, 0, 0, 20, label, { size: 10.5, weight: 800, color: LIME, w, align: "center", ls: 0.5 }); return g;
}
// Event times (M5): Planning owns gate, start, end and time zone. Tracking stores only StartsAt.
const TIMES = { gate: "Sat Dec 12, 06:30", start: "Sat Dec 12, 09:00", end: "Sun Dec 13, 13:00", tz: "Central (America/Chicago)", inviteEnds: "Sun Dec 13, 09:00" };
// Offline pack (M6): Tracking's formula — tiles × 50 KiB; warn above 12,000 tiles, refuse above 40,000; event pack max zoom 18.
const PACK = { zoom: "13–16", tiles: "≈ 30 tiles", size: "about 1.5 MB" };
// Radio (M17): legal US channels by default (FRS/GMRS/MURS); licensed bands are opt-in.
const NETS_RAVEN = [["Command", "BARON", "GMRS 20", "462.6750", "GMRS 18 · 462.6250"], ["Hammer (1st Plt)", "KNOX", "FRS 1", "462.5625", "FRS 2 · 462.5875"], ["Viper (1-1)", "VIPER", "FRS 8", "467.5625", "—"], ["Anvil (2nd Plt)", "—", "FRS 3", "462.6125", "FRS 4 · 462.6375"], ["Event marshals", "—", "MURS 1", "151.8200", "—"]];

// ---- Facebook-first sharing (Hex 2026-12-05: "planning is in facebook groups and group messaging") ----
// Link preview card as Facebook, Messenger and iMessage render the Raven link (og:image, og:title, og:description).
function linkPreview(p, x, y, w, o = {}) {
  const g = G(p, "link preview (og card)", x, y, w, o.h || 210, "#242833", { r: 10, stroke: W.line });
  const ih = (o.h || 210) - 78; const im = G(g, "og:image", 0, 0, w, ih, null, { r: 0 }); aerial(im, 0, 0, w, ih, 33); R(im, 0, 0, w, ih, "#0B0D12", { op: 0.55 });
  R(im, 16, ih - 54, 5, 38, FX.blu, { r: 2.5 }); T(im, 30, ih - 56, "Task Force Raven · BLUFOR", { size: 17, weight: 800, color: "#FFFFFF" }); T(im, 30, ih - 32, "OP: KESTREL RIDGE · Dec 12–13", { size: 12.5, color: "#E6E9EF" });
  T(g, 12, ih + 8, "BLUFOR.HEXCEPTION.COM", { size: 10.5, weight: 600, color: W.muted, ls: 0.4 });
  T(g, 12, ih + 24, "Join Task Force Raven (BLUFOR)", { size: 13.5, weight: 700, color: W.fg, w: w - 24 });
  T(g, 12, ih + 44, "OP: KESTREL RIDGE · Dec 12–13 · 36 places left", { size: 12, color: W.muted, w: w - 24 });
  return g;
}
// Share targets: Facebook group and group text first; Discord is one option among several. Generic icons only.
function shareRow(p, x, y, o = {}) {
  const items = o.items || [["users", "Facebook group", true], ["mail", "Group text", true], ["send", "Messenger", false], ["phone", "WhatsApp", false], ["share", "Discord", false], ["mail", "Email", false]];
  let cx = x; items.forEach(([ic, t, main]) => { const w = tw(t, 13, 600) + 46; const g = G(p, "share: " + t, cx, y, w, 34, main ? "#18213A" : W.panel, { r: 17, stroke: main ? W.accent : W.line });
    IC(g, ic, 12, 8, 18, main ? LINK : W.muted); TC(g, 34, 0, 34, t, { size: 13, weight: 600, color: W.fg }); cx += w + 8; });
  return cx - x;
}
// Facebook / Messenger in-app browser chrome (where most players open the Raven link). Replaces the Safari bar.
function mInApp(b, host, app = "Facebook") {
  const g = G(b, "in-app browser bar (" + app + ")", 0, b.height - 82, b.width, 82, "#0B0C10"); hr(g, 0, 0, b.width, "#22252E");
  IC(g, "x", 16, 18, 20, W.fg); T(g, 50, 10, host, { size: 13.5, weight: 600, color: W.fg }); T(g, 50, 30, "In " + app + "'s browser", { size: 11.5, color: W.muted });
  IC(g, "dots", b.width - 40, 18, 20, W.fg);
  R(g, b.width / 2 - 67, 70, 134, 5, "#FFFFFF", { r: 3, name: "home indicator" });
}
