// BLUFOR 1.0.2 design kit — shared tokens, primitives and widgets for the Penpot plugin API.
// Every screen file is run as: lib.js + <screen>.js through penpot-mcp-exec.py (one execute_code call).
// Colors are taken from the shipped apps: web = apps/web/src/styles.css :root; iOS = system dark
// (captures design/current-app/screens/ios); Android tactical = captures/android (gold accent).

const W = { bg:"#14161B", panel:"#1C1F27", line:"#2A2E39", fg:"#E6E9EF", muted:"#8B93A5", accent:"#3D7DFF",
  err:"#FF6B5C", ok:"#3ECF8E", warn:"#E0A040", ink:"#0F1116", focus:"#3D7DFF" };
const I = { bg:"#000000", g1:"#1C1C1E", g2:"#2C2C2E", g3:"#3A3A3C", sep:"#38383A", fg:"#FFFFFF", sec:"#98989F",
  ter:"#7C7C80", blue:"#0A84FF", red:"#FF453A", green:"#30D158", orange:"#FF9F0A", yellow:"#FFD60A",
  lime:"#C6F28A", scrim:"#0F0F0F" };
const A = { bg:"#0B0F0C", s1:"#151A16", s2:"#1F2620", line:"#2E362F", fg:"#E6E1E5", sec:"#A8AFA6", gold:"#C8A54A",
  nav:"#1F1E25", navSel:"#4A4458", red:"#FF6B5C", green:"#6FCF7F" };
const FONT = "Inter";      // stand-in for SF Pro / system-ui / Roboto (Penpot has no SF Pro)
const MONO = "JetBrains Mono";

const F = (c, o = 1) => [{ fillColor: c, fillOpacity: o }];
const SK = (c, w = 1, o = {}) => [{ strokeColor: c, strokeOpacity: o.op ?? 1, strokeWidth: w,
  strokeStyle: o.dash ? "dashed" : "solid", strokeAlignment: o.align || "inner" }];

function at(p, s, x, y) { p.appendChild(s); s.x = p.x + x; s.y = p.y + y; return s; }

// The driver (run.py) opens the page named in the screen file's "// @page" line in a separate call;
// openPage() is async, so shapes created in the same call would land on the old page.
function pageNamed(name) {
  if (penpot.currentPage.name !== name) throw new Error("wrong page: " + penpot.currentPage.name + " (want " + name + ")");
  return penpot.currentPage;
}
// Remove an old top-level board of this name so a screen file can be re-run after a review fix.
function freshBoard(name, x, y, w, h, fill) {
  for (const s of penpot.currentPage.root.children.slice()) { if (s.name === name) s.remove(); }
  const b = penpot.createBoard(); b.name = name; b.resize(w, h); b.x = x; b.y = y;
  b.fills = fill ? F(fill) : []; b.clipContent = true;
  return b;
}
function G(p, name, x, y, w, h, fill, o = {}) {            // nested container board
  const b = penpot.createBoard(); b.name = name; b.resize(w, h); at(p, b, x, y);
  b.fills = fill ? F(fill, o.op ?? 1) : []; if (o.r != null) b.borderRadius = o.r;
  if (o.stroke) b.strokes = SK(o.stroke, o.sw || 1);
  b.clipContent = o.clip ?? true; return b;
}
function R(p, x, y, w, h, fill, o = {}) {
  const s = penpot.createRectangle(); s.resize(Math.max(w, 0.5), Math.max(h, 0.5)); at(p, s, x, y);
  s.fills = fill ? F(fill, o.op ?? 1) : []; if (o.r != null) s.borderRadius = o.r;
  if (o.stroke) s.strokes = SK(o.stroke, o.sw || 1, { dash: o.dash, op: o.sop });
  if (o.name) s.name = o.name; return s;
}
function E(p, x, y, w, h, fill, o = {}) {
  const s = penpot.createEllipse(); s.resize(w, h); at(p, s, x, y);
  s.fills = fill ? F(fill, o.op ?? 1) : []; if (o.stroke) s.strokes = SK(o.stroke, o.sw || 1);
  if (o.name) s.name = o.name; return s;
}
// Text. o: size, weight, color, w (wrap width), align, lh, ls, font, op, upper, name
function T(p, x, y, str, o = {}) {
  const t = penpot.createText(o.upper ? String(str).toUpperCase() : String(str)); at(p, t, x, y);
  t.fontFamily = o.font || FONT; t.fontSize = String(o.size || 15); t.fontWeight = String(o.weight || 400);
  t.lineHeight = String(o.lh || 1.3); if (o.ls != null) t.letterSpacing = String(o.ls);
  t.fills = F(o.color || W.fg, o.op ?? 1);
  if (o.w) { t.growType = "fixed"; t.resize(o.w, Math.ceil((o.size || 15) * (o.lh || 1.3))); t.growType = "auto-height"; }
  if (o.align) t.align = o.align;
  if (o.name) t.name = o.name;
  t.x = p.x + x; t.y = p.y + y; return t;
}
// Text vertically centred in a box of height h starting at y.
function TC(p, x, y, h, str, o = {}) { const sz = o.size || 15, lh = o.lh || 1.2; return T(p, x, y + (h - sz * lh) / 2, str, { ...o, lh }); }

// ---- icons: 24-unit stroke paths, recoloured and scaled -----------------------------------------
const ICON = {
  check: "M5 12.5l4.5 4.5L19 7.5",
  chevDown: "M6 9l6 6 6-6", chevRight: "M9 6l6 6-6 6", chevLeft: "M15 6l-6 6 6 6", chevUpDown: "M8 9l4-4 4 4M8 15l4 4 4-4",
  plus: "M12 5v14M5 12h14", x: "M6 6l12 12M18 6L6 18",
  copy: "M9 9h10v10H9zM5 15V5h10",
  warn: "M12 3l10 18H2zM12 10v5M12 18v.5",
  info: "M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM12 11v6M12 7.5v.5",
  key: "M14 10a4 4 0 1 1 0-.01M10.5 12.5L3 20M6 17l2 2M8 15l2 2",
  qr: "M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h3v3h-3zM18 18h3v3h-3zM14 20h2M20 14v2",
  camera: "M3 8h4l2-3h6l2 3h4v12H3zM12 10a4 4 0 1 0 0 8 4 4 0 0 0 0-8z",
  map: "M3 6l6-3 6 3 6-3v15l-6 3-6-3-6 3zM9 3v15M15 6v15",
  flag: "M5 21V4M5 4h11l-2 4 2 4H5",
  users: "M9 11a3.5 3.5 0 1 0 0-7 3.5 3.5 0 0 0 0 7zM2 20c0-4 3-6 7-6s7 2 7 6M16 4.5a3.5 3.5 0 0 1 0 6.5M18 14c2.5.6 4 2.5 4 6",
  download: "M12 3v12M7 10l5 5 5-5M4 19h16",
  search: "M10.5 4a6.5 6.5 0 1 0 0 13 6.5 6.5 0 0 0 0-13zM15.5 15.5L21 21",
  pin: "M12 21s-7-6.5-7-12a7 7 0 0 1 14 0c0 5.5-7 12-7 12zM12 6.5a2.5 2.5 0 1 0 0 5 2.5 2.5 0 0 0 0-5z",
  layers: "M12 3l9 5-9 5-9-5zM3 13l9 5 9-5",
  gear: "M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6zM12 2v3M12 19v3M2 12h3M19 12h3M4.9 4.9l2.1 2.1M17 17l2.1 2.1M4.9 19.1L7 17M17 7l2.1-2.1",
  person: "M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM4 21c0-4.5 3.5-7 8-7s8 2.5 8 7",
  locate: "M12 2v4M12 18v4M2 12h4M18 12h4M12 7a5 5 0 1 0 0 10 5 5 0 0 0 0-10z",
  calendar: "M4 6h16v15H4zM4 10h16M8 3v5M16 3v5",
  clock: "M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM12 7v5l3 3",
  share: "M12 3v12M7 8l5-5 5 5M5 13v8h14v-8",
  trash: "M4 7h16M9 7V4h6v3M6 7l1 14h10l1-14",
  ext: "M14 4h6v6M20 4l-9 9M18 14v6H4V6h6",
  book: "M4 4h7a2 2 0 0 1 2 2v14a2 2 0 0 0-2-2H4zM20 4h-7a2 2 0 0 0-2 2v14a2 2 0 0 1 2-2h7z",
  plug: "M9 2v5M15 2v5M6 7h12v4a6 6 0 0 1-12 0zM12 17v5",
  code: "M8 7l-5 5 5 5M16 7l5 5-5 5",
  home: "M3 11l9-8 9 8M5 9.5V21h14V9.5",
  capture: "M3 8h4l2-3h6l2 3h4v12H3zM12 10a4 4 0 1 0 0 8 4 4 0 0 0 0-8z",
  inbox: "M3 13l3-8h12l3 8v7H3zM3 13h5l1.5 2.5h5L16 13h5",
  list: "M8 6h13M8 12h13M8 18h13M3.5 6h.5M3.5 12h.5M3.5 18h.5",
  wifiOff: "M2 8.5a15 15 0 0 1 20 0M5.5 12a10 10 0 0 1 13 0M9 15.5a5 5 0 0 1 6 0M12 19v.5M3 3l18 18",
  eye: "M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12zM12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6z",
  lock: "M5 11h14v10H5zM8 11V7a4 4 0 0 1 8 0v4",
  sidebar: "M3 4h18v16H3zM9 4v16",
  torch: "M8 2h8v5l-2 3v12h-4V10L8 7zM8 7h8M12 13v2",
  refresh: "M20 11a8 8 0 1 0-2.3 5.7M20 4v7h-7",
};
function IC(p, name, x, y, size = 20, color = W.fg, sw = 2) {
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24"><path d="${ICON[name]}" fill="none" stroke="${color}" stroke-width="${sw}" stroke-linecap="round" stroke-linejoin="round"/></svg>`;
  const g = penpot.createShapeFromSvg(svg); g.name = "icon/" + name;
  p.appendChild(g); g.resize(size, size); g.x = p.x + x; g.y = p.y + y; return g;
}
function SVG(p, svg, x, y, w, h, name) {
  const g = penpot.createShapeFromSvg(svg); if (name) g.name = name;
  p.appendChild(g); if (w) g.resize(w, h); g.x = p.x + x; g.y = p.y + y; return g;
}
function wedge(p, x, y, s) {                                   // brand mark (design/brand/icons/wedge.svg)
  const c = (cx, cy, r) => `<circle cx="${cx}" cy="${cy}" r="${r}"/>`;
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="1024" height="1024" viewBox="0 0 1024 1024"><rect width="1024" height="1024" rx="230" fill="#141C12"/><g fill="#C6F28A">${c(512,280,76)}${c(348,524,60)}${c(676,524,60)}${c(196,748,50)}${c(828,748,50)}${c(512,768,50)}</g></svg>`;
  return SVG(p, svg, x, y, s, s, "brand/wedge");
}

// ---- deterministic aerial placeholder (owner drone ortho look) ------------------------------------
function rng(seed) { let a = seed >>> 0; return () => { a = (a + 0x6D2B79F5) >>> 0; let t = a; t = Math.imul(t ^ t >>> 15, t | 1); t ^= t + Math.imul(t ^ t >>> 7, t | 61); return ((t ^ t >>> 14) >>> 0) / 4294967296; }; }
function aerial(p, x, y, w, h, seed = 7, o = {}) {
  const usgs = o.tone === "usgs";
  const g = G(p, o.name || (usgs ? "USGS satellite placeholder (built-in)" : "aerial placeholder (event base layer)"), x, y, w, h, usgs ? "#6E7366" : "#8A7F5E");
  const r = rng(seed);
  const pal = usgs ? ["#767B6C", "#686D5F", "#7E8274", "#5F6457", "#72776A", "#838778"] : ["#9A8D66", "#7E7652", "#A59A72", "#6F6B48", "#8E8460", "#B0A57C"];
  for (let i = 0; i < 26; i++) R(g, r() * w - 60, r() * h - 60, 120 + r() * 260, 90 + r() * 200, pal[i % pal.length], { op: 0.55, r: 6 });
  let trees = "";
  for (let i = 0; i < (usgs ? 90 : 170); i++) { const cx = r() * w, cy = r() * h, rr = 5 + r() * 16; trees += `<circle cx="${cx.toFixed(1)}" cy="${cy.toFixed(1)}" r="${rr.toFixed(1)}"/>`; }
  SVG(g, `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" viewBox="0 0 ${w} ${h}"><g fill="${usgs ? "#4A5244" : "#3E4A2A"}" fill-opacity="${usgs ? 0.6 : 0.85}">${trees}</g></svg>`, 0, 0, w, h, "tree canopy");
  const road = `M${-10} ${h * 0.62} C ${w * 0.25} ${h * 0.55}, ${w * 0.45} ${h * 0.75}, ${w + 10} ${h * 0.58} M ${w * 0.38} -10 C ${w * 0.42} ${h * 0.3}, ${w * 0.3} ${h * 0.6}, ${w * 0.36} ${h + 10}`;
  SVG(g, `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" viewBox="0 0 ${w} ${h}"><path d="${road}" fill="none" stroke="${usgs ? "#A4A79A" : "#CFC3A0"}" stroke-width="${usgs ? 4 : 7}" stroke-linecap="round"/></svg>`, 0, 0, w, h, "dirt roads");
  let roofs = ""; for (let i = 0; i < 14; i++) { const bx = w * 0.45 + r() * w * 0.3, by = h * 0.3 + r() * h * 0.3; roofs += `<rect x="${bx.toFixed(0)}" y="${by.toFixed(0)}" width="${(14 + r() * 26).toFixed(0)}" height="${(10 + r() * 18).toFixed(0)}"/>`; }
  SVG(g, `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" viewBox="0 0 ${w} ${h}"><g fill="#D9D4C7">${roofs}</g></svg>`, 0, 0, w, h, "structures");
  return g;
}
// AO boundary + grid overlay used on map screens (yellow AO, thin grid like the shipped editor).
function aoOverlay(p, x, y, w, h, o = {}) {
  const cell = o.cell || 110; let grid = "";
  for (let gx = cell; gx < w; gx += cell) grid += `M${gx} 0V${h}`; for (let gy = cell; gy < h; gy += cell) grid += `M0 ${gy}H${w}`;
  const pts = `${w * 0.12},${h * 0.14} ${w * 0.86},${h * 0.1} ${w * 0.9},${h * 0.84} ${w * 0.16},${h * 0.9}`;
  SVG(p, `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" viewBox="0 0 ${w} ${h}"><path d="${grid}" stroke="#101010" stroke-opacity="0.45" stroke-width="1"/><polygon points="${pts}" fill="none" stroke="#FFD23D" stroke-width="3"/></svg>`, x, y, w, h, "AO boundary + grid");
}

// ============================ WEB widgets (apps/web styles.css) =====================================
function wBtn(p, x, y, label, o = {}) {           // kind: primary | ghost | danger | link ; sm
  const sm = o.sm, h = o.h || (sm ? 30 : 38), size = o.size || (sm ? 13 : 15);
  const w = o.w || Math.round(label.length * size * 0.58 + (sm ? 22 : 30) + (o.icon ? size + 6 : 0));
  const kind = o.kind || "primary";
  const fill = kind === "primary" ? W.accent : kind === "danger" ? "#3A1D1D" : kind === "dangerSolid" ? "#D9443A" : W.panel;
  const g = G(p, `button/${kind}${sm ? "-sm" : ""}: ${label}`, x, y, w, h, kind === "link" ? null : fill, { r: 8, stroke: kind === "ghost" ? W.line : kind === "danger" ? "#7A2E2A" : null });
  const tc = kind === "primary" || kind === "dangerSolid" ? "#FFFFFF" : kind === "danger" ? W.err : kind === "link" ? W.accent : W.fg;
  let tx = (sm ? 11 : 15); if (o.icon) { IC(g, o.icon, tx, (h - size - 2) / 2, size + 2, tc); tx += size + 8; }
  if (o.center !== false && !o.icon) { TC(g, 0, 0, h, label, { size, weight: 600, color: tc, w, align: "center" }); }
  else TC(g, tx, 0, h, label, { size, weight: 600, color: tc });
  if (o.disabled) g.opacity = 0.45;
  return g;
}
function wLabel(p, x, y, label, o = {}) { return T(p, x, y, label, { size: 13, color: o.color || W.muted, weight: o.weight || 500 }); }
// Input with label above. o: value, placeholder, w, err, focus, mono, hint, suffix
function wInput(p, x, y, label, o = {}) {
  const w = o.w || 260, h = o.h || 38;
  const extra = o.hint || o.errText ? 6 + 17 * Math.ceil(String(o.hint || o.errText).length * 6.2 / (w - 4)) : 0;
  const g = G(p, `input: ${label}`, x, y, w, (label ? 20 : 0) + h + extra, null, { clip: false });
  if (label) wLabel(g, 0, 0, label + (o.req ? "  *" : ""));
  const box = G(g, "field", 0, label ? 20 : 0, w, h, W.panel, { r: 8, stroke: o.err ? W.err : o.focus ? W.focus : W.line, sw: o.err || o.focus ? 2 : 1 });
  const has = o.value != null && o.value !== "";
  TC(box, 12, 0, h, has ? o.value : (o.placeholder || ""), { size: o.size || 14, color: has ? W.fg : "#5F6678", font: o.mono ? MONO : FONT });
  if (o.suffix) IC(box, o.suffix, w - 32, (h - 18) / 2, 18, W.muted);
  if (o.errText) { IC(g, "warn", 0, (label ? 20 : 0) + h + 5, 14, W.err); T(g, 20, (label ? 20 : 0) + h + 3, o.errText, { size: 12.5, color: W.err, w: w - 20 }); }
  else if (o.hint) T(g, 0, (label ? 20 : 0) + h + 5, o.hint, { size: 12, color: W.muted, w, lh: 1.4 });
  return g;
}
function wCheck(p, x, y, on, label, o = {}) {
  const g = G(p, `checkbox: ${on ? "on" : "off"}`, x, y, o.w || 260, o.h || 19 * Math.ceil(label.length * 7.2 / ((o.w || 260) - 30)), null, { clip: false });
  const b = R(g, 0, 1, 20, 20, on ? W.accent : W.panel, { r: 5, stroke: on ? null : (o.err ? W.err : "#5F6678"), sw: 1.5 });
  if (on) IC(g, "check", 2, 3, 16, "#FFFFFF", 3);
  T(g, 30, 0, label, { size: 13.5, color: W.fg, w: (o.w || 260) - 30, lh: 1.4, weight: o.weight || 400 });
  return g;
}
function wPanel(p, x, y, w, h, title, o = {}) {
  const g = G(p, `panel: ${title}`, x, y, w, h, W.panel, { r: 10, stroke: o.focus ? "#34405C" : W.line });
  T(g, 14, 14, (o.collapsed ? "▸  " : "▾  ") + title.toUpperCase(), { size: 12.5, weight: 700, color: W.muted, ls: 0.6 });
  if (o.badge) { const bw = o.badge.length * 7 + 16; const bb = G(g, "badge", w - bw - 12, 11, bw, 20, o.badgeFill || "#173A2B", { r: 10 }); TC(bb, 0, 0, 20, o.badge, { size: 11, weight: 700, color: o.badgeColor || W.ok, w: bw, align: "center" }); }
  return g;
}
function wNote(p, x, y, w, text, o = {}) {                       // callout: warn | info | err | ok
  const kind = o.kind || "warn";
  const col = { warn: W.warn, info: "#7FA6FF", err: W.err, ok: W.ok }[kind];
  const bg = { warn: "#2B2414", info: "#18213A", err: "#2E1A1A", ok: "#142A20" }[kind];
  const lines = Math.max(1, Math.ceil(text.length * 6.9 / (w - 44)));
  const h = o.h || 16 + lines * 18 + (o.title ? 20 : 0);
  const g = G(p, `note/${kind}`, x, y, w, h, bg, { r: 8, stroke: col, sw: 1 });
  IC(g, o.icon || (kind === "info" ? "info" : kind === "ok" ? "check" : "warn"), 10, 10, 16, col);
  let ty = 8; if (o.title) { T(g, 34, ty, o.title, { size: 13, weight: 700, color: col, w: w - 44 }); ty += 20; }
  T(g, 34, ty, text, { size: 12.5, color: o.textColor || W.fg, w: w - 44, lh: 1.4 });
  return g;
}
function wChrome(b, o = {}) {                                     // global header + event subhead + tabs
  const w = b.width;
  const hd = G(b, "header", 0, 0, w, 56, W.bg); R(hd, 0, 55, w, 1, W.line);
  T(hd, 24, 17, "BLUFOR", { size: 17, weight: 800 }); T(hd, 96, 18, "· Command", { size: 15, color: W.fg });
  T(hd, 190, 18, "Events", { size: 15, color: W.accent, weight: o.tab === "events" ? 700 : 400 });
  if (o.settings !== false) { T(hd, w - 230, 18, "Settings", { size: 15, color: o.tab === "settings" ? W.fg : W.accent, weight: o.tab === "settings" ? 700 : 400 }); }
  wBtn(hd, w - 124, 9, "Sign out", { w: 100 });
  if (o.event === false) return 56;
  const sh = G(b, "event subhead", 0, 56, w, 60, W.panel); R(sh, 0, 59, w, 1, W.line);
  const bk = G(sh, "back", 24, 14, 34, 32, null, { r: 8, stroke: W.line }); IC(bk, "chevLeft", 7, 6, 20, W.fg);
  T(sh, 72, 9, "OP: KESTREL RIDGE", { size: 16, weight: 700 }); T(sh, 72, 32, "12/12/2026 · Kestrel Ranch, Dripping Springs, Texas", { size: 13, color: W.muted });
  const st = G(sh, "status", w - 130, 18, 106, 24, null, { r: 12, stroke: W.accent }); TC(st, 0, 0, 24, "SCHEDULED", { size: 11, weight: 700, color: W.accent, w: 106, align: "center", ls: 0.6 });
  const tb = G(b, "tabs", 0, 116, w, 46, W.bg); R(tb, 0, 45, w, 1, W.line);
  let tx = 24; for (const t of ["Overview", "Roster", "Map", "Live", "Reports", "Log", "TAK"]) {
    const on = t === (o.etab || "Map"); TC(tb, tx + 12, 0, 46, t, { size: 15, weight: 600, color: on ? W.fg : W.muted });
    if (on) R(tb, tx, 43, t.length * 9 + 24, 2, W.accent); tx += t.length * 9 + 40; }
  return 162;
}

// ============================ iOS widgets (system dark) ============================================
function iStatus(p, o = {}) {
  const g = G(p, "status bar", 0, 0, p.width, 54, o.fill || null);
  T(g, o.duo ? 28 : 40, 17, o.time || "9:41", { size: 17, weight: 600, color: "#FFFFFF" });
  const rx = p.width - (o.duo ? 28 : 40);
  for (let i = 0; i < 4; i++) R(g, rx - 74 + i * 5.5, 27 - i * 2.5, 3.5, 5 + i * 2.5, "#FFFFFF", { r: 1 });
  SVG(g, `<svg xmlns="http://www.w3.org/2000/svg" width="18" height="13" viewBox="0 0 18 13"><path d="M9 12.5l2.6-3a3.6 3.6 0 0 0-5.2 0zM2.5 5.5a9.3 9.3 0 0 1 13 0l-1.6 1.8a7 7 0 0 0-9.8 0zM0 3a12.8 12.8 0 0 1 18 0l-1.5 1.7A10.5 10.5 0 0 0 1.5 4.7z" fill="#FFFFFF"/></svg>`, rx - 46, 20, 18, 13, "wifi");
  R(g, rx - 24, 19, 24, 12, null, { r: 3.5, stroke: "#FFFFFF", sw: 1 }); R(g, rx - 22, 21, 18, 8, "#FFFFFF", { r: 2 });
  if (!o.duo) { R(g, p.width / 2 - 63, 11, 126, 37, "#000000", { r: 19, name: "dynamic island" }); }
  return g;
}
function iHome(p) { R(p, p.width / 2 - 72, p.height - 9, 144, 5, "#FFFFFF", { r: 3, name: "home indicator" }); }
// iOS prominent / bordered / plain button. kind: prominent | bordered | plain | destructive | destructivePlain
function iBtn(p, x, y, w, label, o = {}) {
  const kind = o.kind || "prominent", h = o.h || 50, size = o.size || 17;
  const fill = { prominent: o.tint || I.blue, bordered: I.g2, plain: null, destructive: "#3A1A18", destructivePlain: null, light: "#FFFFFF" }[kind];
  const col = { prominent: o.fg || "#FFFFFF", bordered: o.fg || I.blue, plain: I.blue, destructive: I.red, destructivePlain: I.red, light: "#000000" }[kind];
  const g = G(p, `button/${kind}: ${label}`, x, y, w, h, fill, { r: o.r ?? h / 2 });
  const tw = label.length * size * 0.55 + (o.icon ? size + 10 : 0);
  let tx = o.align === "left" ? 16 : (w - tw) / 2;
  if (o.icon) { IC(g, o.icon, tx, (h - size - 4) / 2, size + 4, col, 2.2); tx += size + 10; }
  TC(g, tx, 0, h, label, { size, weight: o.weight || 600, color: col });
  if (o.disabled) g.opacity = 0.4;
  return g;
}
function iField(p, x, y, w, o = {}) {           // rounded field; o.label above (footnote), value/placeholder
  const h = o.h || 50; let oy = 0;
  const g = G(p, `field: ${o.label || o.placeholder}`, x, y, w, h + (o.label ? 24 : 0) + (o.hint || o.err ? 24 : 0), null, { clip: false });
  if (o.label) { T(g, 4, 0, o.label, { size: 13, weight: 600, color: I.sec }); oy = 22; }
  const box = G(g, "box", 0, oy, w, h, I.g1, { r: 12, stroke: o.err ? I.red : o.focus ? I.blue : null, sw: 2 });
  const has = o.value != null && o.value !== "";
  if (o.icon) IC(box, o.icon, 14, (h - 20) / 2, 20, I.sec);
  TC(box, o.icon ? 44 : 16, 0, h, has ? o.value : o.placeholder, { size: o.size || 17, color: has ? I.fg : I.ter, font: o.mono ? MONO : FONT, weight: o.mono ? 600 : 400, ls: o.mono ? 1.5 : 0 });
  if (o.trail) TC(box, w - 96, 0, h, o.trail, { size: 17, color: I.blue, weight: 600, w: 80, align: "right" });
  if (o.err) T(g, 4, oy + h + 6, o.err, { size: 13, color: I.red, w: w - 8 });
  else if (o.hint) T(g, 4, oy + h + 6, o.hint, { size: 13, color: I.sec, w: w - 8 });
  return g;
}
// grouped list section: rows = [{title, sub, trail, icon, iconColor, chevron, check, danger, pill}]
function iList(p, x, y, w, rows, o = {}) {
  const rh = o.rh || 60; const hdr = o.header ? 30 : 0;
  const g = G(p, `list: ${o.header || "rows"}`, x, y, w, hdr + rows.length * rh + (o.footer ? 40 : 0), null, { clip: false });
  if (o.header) T(g, 16, 4, o.header, { size: 13, weight: 600, color: I.sec, upper: true, ls: 0.4 });
  const box = G(g, "group", 0, hdr, w, rows.length * rh, o.cell || I.g1, { r: 14 });
  rows.forEach((r, i) => {
    const ry = i * rh; const row = G(box, `row: ${r.title}`, 0, ry, w, rh, r.sel ? "#16263F" : null);
    let tx = 16;
    if (r.icon) { const ib = G(row, "icon", 14, (rh - 32) / 2, 32, 32, r.iconBg || I.g3, { r: 8 }); IC(ib, r.icon, 6, 6, 20, r.iconColor || I.fg); tx = 58; }
    if (r.radio !== undefined) { E(row, 16, (rh - 24) / 2, 24, 24, r.radio ? I.blue : null, { stroke: r.radio ? null : I.ter, sw: 2 }); if (r.radio) E(row, 23, (rh - 24) / 2 + 7, 10, 10, "#FFFFFF"); tx = 54; }
    const tw = w - tx - (r.trail ? r.trail.length * 8.5 + 40 : r.pill ? r.pill.length * 7.5 + 58 : 40);
    if (r.sub) { T(row, tx, rh / 2 - 21, r.title, { size: 17, weight: r.bold ? 600 : 400, color: r.danger ? I.red : I.fg, w: tw }); T(row, tx, rh / 2 + 2, r.sub, { size: 14, color: r.subColor || I.sec, w: tw }); }
    else TC(row, tx, 0, rh, r.title, { size: 17, weight: r.bold ? 600 : 400, color: r.danger ? I.red : r.link ? I.blue : I.fg });
    if (r.pill) { const pw = r.pill.length * 7.5 + 18; const pl = G(row, "pill", w - pw - (r.chevron ? 40 : 16), (rh - 24) / 2, pw, 24, r.pillBg || "#14361F", { r: 12 }); TC(pl, 0, 0, 24, r.pill, { size: 12, weight: 700, color: r.pillColor || I.green, w: pw, align: "center" }); }
    if (r.trail) TC(row, w - 236 - (r.chevron ? 40 : 18), 0, rh, r.trail, { size: 15, color: r.trailColor || I.sec, weight: r.trailWeight || 400, w: 236, align: "right" });
    if (r.chevron) IC(row, "chevRight", w - 30, (rh - 16) / 2, 16, I.ter, 2.5);
    if (r.check) IC(row, "check", w - 36, (rh - 22) / 2, 22, I.blue, 2.6);
    if (i < rows.length - 1) R(row, tx, rh - 0.5, w - tx, 0.5, I.sep);
  });
  if (o.footer) T(g, 16, hdr + rows.length * rh + 8, o.footer, { size: 13, color: I.sec, w: w - 32, lh: 1.35 });
  return g;
}
// floating capsule tab bar (iOS 26 look in the captures)
function iTabBar(p, sel = "Map", o = {}) {
  const w = o.w || 362, x = o.x ?? (p.width - w) / 2, y = p.height - 34 - 62;
  const g = G(p, "tab bar", x, y, w, 62, "#121212", { r: 31, stroke: "#2A2A2A" });
  const tabs = [["Map", "map"], ["Capture", "capture"], ["Reports", "inbox"], ["Orders", "list"], ["Roster", "users"]];
  const tw = (w - 8) / 5;
  tabs.forEach(([t, ic], i) => { const on = t === sel; const tx = 4 + i * tw;
    if (on) R(g, tx, 4, tw, 54, "#2C2C2E", { r: 27 });
    IC(g, ic, tx + tw / 2 - 11, 11, 22, on ? I.blue : "#FFFFFF", 2.2);
    T(g, tx, 36, t, { size: 11, weight: 600, color: on ? I.blue : "#FFFFFF", w: tw, align: "center" }); });
  return g;
}
function iSheet(p, y, title, o = {}) {           // modal sheet with grabber + nav row
  const g = G(p, `sheet: ${title}`, o.x || 0, y, o.w || p.width, p.height - y, I.g1, { r: 0 });
  g.borderRadiusTopLeft = 34; g.borderRadiusTopRight = 34; g.borderRadiusBottomLeft = 0; g.borderRadiusBottomRight = 0;
  R(g, g.width / 2 - 18, 6, 36, 5, "#5A5A5E", { r: 3, name: "grabber" });
  if (o.left) TC(g, 20, 18, 44, o.left, { size: 17, color: I.blue });
  T(g, 0, 28, title, { size: 17, weight: 600, w: g.width, align: "center" });
  if (o.right) TC(g, g.width - o.right.length * 9.5 - 20, 18, 44, o.right, { size: 17, color: I.blue, weight: 600 });
  return g;
}
// Map basemap chip row (ContentView.basemapChips): scrim capsule, 44pt chips, selected = white.
function iChips(p, x, y, labels, sel, o = {}) {
  const widths = labels.map(l => Math.round(l.length * 8.6 + 28)); const w = widths.reduce((a, b) => a + b, 0) + 6 * (labels.length - 1) + 12;
  const g = G(p, "basemap chips", x, y, o.w || w, 56, I.scrim, { op: 0.82, r: 28 });
  let cx = 6; labels.forEach((l, i) => { const on = l === sel; const c = G(g, `chip: ${l}`, cx, 6, widths[i], 44, on ? "#FFFFFF" : null, { r: 22 });
    TC(c, 0, 0, 44, l, { size: 15, weight: 600, color: on ? "#000000" : "#FFFFFF", w: widths[i], align: "center" }); cx += widths[i] + 6; });
  return g;
}
function iMapBtn(p, x, y, icon, o = {}) { const g = G(p, `map button: ${icon}`, x, y, 48, 48, I.scrim, { op: 0.82, r: 24 }); IC(g, icon, 13, 13, 22, o.color || "#FFFFFF", 2.2); return g; }
function player(p, x, y, label, color = "#3D9BFF", o = {}) {
  const g = G(p, `player: ${label}`, x - 9, y - 9, 120, 24, null, { clip: false });
  E(g, 0, 0, 18, 18, color, { stroke: "#FFFFFF", sw: 2.5 });
  if (label) { const lw = label.length * 7.4 + 12; const t = G(g, "callsign", 22, -1, lw, 20, "#000000", { op: 0.7, r: 5 }); TC(t, 6, 0, 20, label, { size: 12, weight: 700, color: "#FFFFFF" }); }
  return g;
}
function objective(p, x, y, label) { const g = G(p, `objective: ${label}`, x - 16, y - 16, 32, 32, "#B8322A", { r: 6, stroke: "#FFFFFF", sw: 2 }); TC(g, 0, 0, 32, label, { size: 12, weight: 800, color: "#FFFFFF", w: 32, align: "center" }); return g; }
function attribution(p, x, y, text, o = {}) {
  const w = o.w || Math.round(text.length * 6.4 + 34);
  const g = G(p, "attribution", x, y, w, 24, "#FFFFFF", { op: 0.86, r: 6 });
  TC(g, 8, 0, 24, text, { size: 11.5, color: "#1B1B1B", weight: 500 });
  const i = G(g, "info", w - 22, 3, 18, 18, "#1B1B1B", { r: 9 }); TC(i, 0, 0, 18, "i", { size: 11, weight: 800, color: "#FFFFFF", w: 18, align: "center" });
  return g;
}

// ============================ Android tactical widgets ==============================================
function aStatus(p) { const g = G(p, "status bar", 0, 0, p.width, 32, null); T(g, 24, 7, "4:44", { size: 14, weight: 500, color: "#FFFFFF" }); R(g, p.width - 40, 10, 9, 13, "#FFFFFF", { r: 1.5 }); R(g, p.width - 60, 11, 14, 12, "#FFFFFF", { r: 1 }); return g; }
function aNav(p, sel = "Map") {
  const g = G(p, "navigation bar", 0, p.height - 92, p.width, 92, A.nav);
  const tabs = [["Map", "map"], ["Capture", "capture"], ["Reports", "inbox"], ["Orders", "list"], ["Roster", "users"]]; const tw = p.width / 5;
  tabs.forEach(([t, ic], i) => { const on = t === sel; const cx = i * tw + tw / 2;
    if (on) R(g, cx - 32, 10, 64, 32, A.navSel, { r: 16 });
    IC(g, ic, cx - 12, 14, 24, on ? "#FFFFFF" : "#A9A6B0", 2.2);
    T(g, i * tw, 48, t, { size: 13, weight: on ? 700 : 500, color: on ? "#FFFFFF" : "#A9A6B0", w: tw, align: "center" }); });
  R(g, p.width / 2 - 54, 80, 108, 4, "#FFFFFF", { r: 2 });
  return g;
}
function aBtn(p, x, y, w, label, o = {}) {
  const kind = o.kind || "filled", h = o.h || 48;
  const g = G(p, `button/${kind}: ${label}`, x, y, w, h, kind === "filled" ? A.gold : kind === "tonal" ? A.s2 : null, { r: h / 2, stroke: kind === "outlined" ? "#6E776C" : null });
  TC(g, 0, 0, h, label, { size: 15, weight: 600, color: kind === "filled" ? "#1A1405" : A.gold, w, align: "center" });
  return g;
}

// ---- shared bits for the home redesign --------------------------------------------------------------
function qr(p, x, y, size, seed = 3) {                 // QR-looking placeholder (finder squares + modules)
  const n = 29, m = size / n, r = rng(seed); let d = "";
  const fin = (fx, fy) => { d += `M${fx} ${fy}h7v7h-7zM${fx + 1} ${fy + 1}v5h5v-5zM${fx + 2} ${fy + 2}h3v3h-3z`; };
  for (let i = 0; i < n; i++) for (let j = 0; j < n; j++) {
    const inF = (i < 8 && j < 8) || (i > n - 9 && j < 8) || (i < 8 && j > n - 9);
    if (!inF && r() > 0.52) d += `M${i} ${j}h1v1h-1z`; }
  fin(0, 0); fin(n - 7, 0); fin(0, n - 7);
  const g = G(p, "QR code", x, y, size + 24, size + 24, "#FFFFFF", { r: 12 });
  SVG(g, `<svg xmlns="http://www.w3.org/2000/svg" width="${n}" height="${n}" viewBox="0 0 ${n} ${n}"><path d="${d}" fill="#000000" fill-rule="evenodd"/></svg>`, 12, 12, size, size, "modules");
  return g;
}
// NEW: game switcher pill in the map header (tap = switch game sheet)
function iGamePill(p, x, y, name, o = {}) {
  const w = o.w || Math.round(name.length * 9.2 + 76);
  const g = G(p, "game switcher (map header)", x, y, w, 44, I.scrim, { op: 0.86, r: 22 });
  E(g, 14, 17, 10, 10, o.dot || I.green);
  TC(g, 32, 0, 44, name, { size: 15, weight: 700, color: "#FFFFFF" });
  IC(g, "chevUpDown", w - 30, 12, 18, "#FFFFFF", 2.2);
  return g;
}
function avatar(p, x, y, initials, s = 44) { const g = G(p, "account button", x, y, s, s, "#2A3A22", { r: s / 2 }); TC(g, 0, 0, s, initials, { size: 16, weight: 700, color: I.lime, w: s, align: "center" }); return g; }
function stateChip(p, x, y, label, kind) {
  const c = { live: ["#14361F", I.green], up: ["#14243F", "#6FB1FF"], past: ["#2C2C2E", I.sec], draft: ["#3A2A10", I.orange] }[kind];
  const w = Math.round(label.length * 7.4 + 20); const g = G(p, `state: ${label}`, x, y, w, 24, c[0], { r: 12 });
  TC(g, 0, 0, 24, label, { size: 12, weight: 700, color: c[1], w, align: "center", ls: 0.3 }); return g;
}
function iNav(p, title, o = {}) {                   // inline nav bar under the status bar
  const g = G(p, "nav bar", 0, 54, p.width, 44, null);
  if (o.left) { if (o.leftIcon) IC(g, "chevLeft", 12, 10, 24, I.blue, 2.6); TC(g, o.leftIcon ? 36 : 20, 0, 44, o.left, { size: 17, color: I.blue }); }
  if (title) TC(g, 0, 0, 44, title, { size: 17, weight: 600, color: I.fg, w: p.width, align: "center" });
  if (o.right) TC(g, p.width - o.right.length * 9.6 - 20, 0, 44, o.right, { size: 17, color: o.rightDisabled ? I.ter : I.blue, weight: 600 });
  return g;
}
function steps(p, x, y, w, n, cur) { const sw = (w - (n - 1) * 6) / n; for (let i = 0; i < n; i++) R(p, x + i * (sw + 6), y, sw, 5, i < cur ? I.blue : I.g3, { r: 3 }); }

// ---- web Editor scaffold (EventLayout + Editor: tools column | resizer | map) ----------------------
function wSelect(p, x, y, w, value, o = {}) { const g = G(p, "select: " + value, x, y, w, 36, W.panel, { r: 8, stroke: W.line }); TC(g, 12, 0, 36, value, { size: 14, color: W.fg }); IC(g, "chevDown", w - 28, 9, 18, W.muted); return g; }
function wEditor(b, o = {}) {
  const top = wChrome(b, { etab: "Map" }); const tw = o.toolsW || 360, H = b.height - top;
  const tools = G(b, "editor-tools", 0, top, tw, H, W.bg); R(b, tw, top, 6, H, W.line, { op: 0.35, name: "editor-resizer" });
  const mapW = b.width - tw - 6; const map = G(b, "editor-map", tw + 6, top, mapW, H, "#3B3F36");
  wLabel(tools, 16, 14, "Base"); wSelect(tools, 16, 34, tw - 32, o.base || "Satellite");
  const coll = (y, t, badge) => wPanel(tools, 16, y, tw - 32, 46, t, { collapsed: true, badge });
  coll(84, "AO boundary", "SET");
  return { top, tools, map, mapW, H, tw, coll };
}
function mapZoom(map, x) { const z = G(map, "zoom control", x, 16, 36, 88, "#FFFFFF", { r: 6 }); IC(z, "plus", 8, 10, 20, "#333333"); R(z, 4, 44, 28, 1, "#DDDDDD"); R(z, 10, 64, 16, 2.5, "#333333"); return z; }
function wModal(b, w, h, title, o = {}) {
  R(b, 0, 0, b.width, b.height, "#05070A", { op: 0.66, name: "modal backdrop" });
  const m = G(b, "dialog: " + title, (b.width - w) / 2, Math.max(120, (b.height - h) / 2 - 40), w, h, W.panel, { r: 14, stroke: W.line });
  T(m, 24, 22, title, { size: 20, weight: 700, color: W.fg, w: w - 80 });
  if (!o.noClose) { const x = G(m, "close", w - 52, 16, 36, 36, null, { r: 8 }); IC(x, "x", 8, 8, 20, W.muted); }
  return m;
}

// vertical flow: const f = flow(48); f(wInput(p, 16, f.y, ...)); — places items one under another
function flow(y0, gap = 14) { const f = (g, extra = 0) => { f.y += g.height + gap + extra; return g; }; f.y = y0; return f; }

// ---- web Settings page scaffold (new: Settings → Account / API tokens / Connected apps) -----------
function wSettings(b, sel) {
  wChrome(b, { event: false, tab: "settings" });
  const nav = G(b, "settings nav", 0, 56, 260, b.height - 56, W.bg); R(nav, 259, 0, 1, b.height - 56, W.line);
  T(nav, 24, 24, "Settings", { size: 22, weight: 700, color: W.fg });
  [["person", "Account"], ["key", "API tokens"], ["plug", "Connected apps (MCP)"], ["book", "Docs"]].forEach(([ic, t], i) => {
    const on = t === sel; const r = G(nav, "nav: " + t, 12, 70 + i * 44, 236, 38, on ? W.panel : null, { r: 8, stroke: on ? W.line : null });
    IC(r, ic, 12, 9, 20, on ? W.fg : W.muted); TC(r, 42, 0, 38, t, { size: 14.5, weight: on ? 700 : 500, color: on ? W.fg : W.muted }); });
  return G(b, "settings content", 260, 56, b.width - 260, b.height - 56, W.bg);
}
function tokenTable(c, x, y, w, rows) {
  const cols = [["Name", 0], ["Access", 0.27], ["Events", 0.44], ["Created", 0.6], ["Last used", 0.73], ["", 0.88]];
  const t = G(c, "token table", x, y, w, 44 + rows.length * 60, W.panel, { r: 10, stroke: W.line });
  cols.forEach(([h, f]) => h && T(t, 18 + f * (w - 36), 14, h.toUpperCase(), { size: 11.5, weight: 700, color: W.muted, ls: 0.6 }));
  R(t, 0, 43, w, 1, W.line);
  rows.forEach((r, i) => { const ry = 44 + i * 60; const row = G(t, "row: " + r.name, 0, ry, w, 60, r.hl ? "#2A1C1C" : null);
    T(row, 18, 12, r.name, { size: 14.5, weight: 600, color: W.fg }); T(row, 18, 33, r.prefix, { size: 12, color: W.muted, font: MONO });
    const ac = G(row, "access", 18 + 0.27 * (w - 36), 18, r.access === "Read and write" ? 112 : 86, 24, r.access === "Read and write" ? "#3A2A10" : "#18213A", { r: 12 });
    TC(ac, 0, 0, 24, r.access, { size: 12, weight: 700, color: r.access === "Read and write" ? W.warn : "#7FA6FF", w: ac.width, align: "center" });
    TC(row, 18 + 0.44 * (w - 36), 0, 60, r.events, { size: 13.5, color: W.fg }); TC(row, 18 + 0.6 * (w - 36), 0, 60, r.created, { size: 13.5, color: W.fg });
    TC(row, 18 + 0.73 * (w - 36), 0, 60, r.used, { size: 13.5, color: r.usedColor || W.fg });
    wBtn(row, w - 104, 14, "Revoke", { kind: "danger", sm: true, w: 86, h: 32 });
    if (i < rows.length - 1) R(row, 0, 59, w, 1, W.line); });
  return t;
}
const TOKENS = [
  { name: "Kestrel map script", prefix: "bfr_pat_8hK2…", access: "Read and write", events: "Events I lead", created: "Dec 1, 2026", used: "2 hours ago" },
  { name: "Roster export (laptop)", prefix: "bfr_pat_Qm7x…", access: "Read only", events: "All my events", created: "Nov 20, 2026", used: "Nov 28, 2026" },
  { name: "Old grid import", prefix: "bfr_pat_Z3pa…", access: "Read and write", events: "Events I lead", created: "Sep 2, 2026", used: "Never", usedColor: W.muted },
];
function tokensPage(b) {
  const c = wSettings(b, "API tokens"); const w = 960;
  T(c, 48, 32, "API tokens", { size: 26, weight: 700, color: W.fg });
  T(c, 48, 72, "A personal token lets your own scripts use the BLUFOR API as you. It can do only what you can do: read your events, and change maps on events you lead.", { size: 14.5, color: W.muted, w: 700, lh: 1.45 });
  wBtn(c, 48 + w - 150, 32, "Create token", { w: 150, icon: "plus" });
  tokenTable(c, 48, 132, w, TOKENS);
  T(c, 48, 132 + 44 + 3 * 60 + 18, "Tokens that are not used for 90 days stop working. Using Claude or ChatGPT? Connect them under Connected apps (MCP); they do not need a token.", { size: 13, color: W.muted, w: w, lh: 1.45 });
  T(c, 48, 132 + 44 + 3 * 60 + 64, "API reference →", { size: 14, weight: 600, color: W.accent });
  return c;
}

// ---- iOS map scene helpers ---------------------------------------------------------------------------
function iMapScene(b, x, y, w, h, o = {}) {
  const m = G(b, "map", x, y, w, h, "#3B3F36");
  if (o.failed) { R(m, 0, 0, w, h, "#2A2C2A"); let d = ""; for (let gx = 0; gx < w; gx += 64) d += `M${gx} 0V${h}`; for (let gy = 0; gy < h; gy += 64) d += `M0 ${gy}H${w}`;
    SVG(m, `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" viewBox="0 0 ${w} ${h}"><path d="${d}" stroke="#3A3D3A" stroke-width="1"/></svg>`, 0, 0, w, h, "empty tiles"); }
  else aerial(m, 0, 0, w, h, o.seed || 44, { tone: o.tone });
  aoOverlay(m, 0, 0, w, h, { cell: o.cell || 96 });
  const px = (fx, fy) => [w * fx, h * fy];
  player(m, ...px(0.5, 0.52), "BARON (you)", "#0A84FF"); player(m, ...px(0.38, 0.44), "VIPER"); player(m, ...px(0.62, 0.4), "KNOX"); player(m, ...px(0.44, 0.63), "DUKE");
  objective(m, ...px(0.7, 0.3), "CP1"); objective(m, ...px(0.28, 0.72), "CP2"); objective(m, ...px(0.76, 0.7), "CP3");
  return m;
}
function iMapTools(b, x, y) { ["layers", "map", "download", "locate"].forEach((ic, i) => iMapBtn(b, x, y + i * 58, ic)); }
function iToast(b, x, y, w, text) { const g = G(b, "toast", x, y, w, 40, I.scrim, { op: 0.88, r: 20 }); TC(g, 0, 0, 40, text, { size: 14, weight: 600, color: "#FFFFFF", w, align: "center" }); return g; }
function iTopTabs(b, sel = "Map", left = 0) {   // regular-width TabView: floating tab bar at the top, centred over the content
  const labels = ["Map", "Capture", "Reports", "Orders", "Roster"]; const w = 470, x = left + (b.width - left - w) / 2;
  const g = G(b, "tab bar (regular width, top)", x, 50, w, 48, "#121212", { op: 0.92, r: 24, stroke: "#2A2A2A" });
  labels.forEach((t, i) => { const on = t === sel; const tw = (w - 8) / 5; if (on) R(g, 4 + i * tw, 4, tw, 40, "#2C2C2E", { r: 20 });
    TC(g, 4 + i * tw, 4, 40, t, { size: 15, weight: 600, color: on ? I.blue : "#FFFFFF", w: tw, align: "center" }); });
  return g;
}

// ---- docs site (hexception.com/apps/blufor/docs/) — same tokens as the web app -----------------------
const DOC_CARDS = [
  { icon: "layers", tag: "NEW IN 1.0.2", title: "Bring your own map", sub: "Base layer", body: "Show players your drone survey or licensed imagery for one event: tile URL, zoom range, credit and imagery rights.", col: "#7FA6FF", bg: "#18213A" },
  { icon: "plug", tag: "NEW IN 1.0.2", title: "Edit maps from Claude or ChatGPT", sub: "MCP server", body: "Connect BLUFOR to your AI assistant, then say “draw my AO around the ranch and import the buildings”.", col: I.lime, bg: "#1A2614" },
  { icon: "key", tag: "NEW IN 1.0.2", title: "API tokens for your scripts", sub: "API tokens", body: "Create, scope and revoke personal tokens. Read only, or read and write on events you lead.", col: W.warn, bg: "#2B2414" },
  { icon: "code", tag: "", title: "API reference", sub: "REST API", body: "Every endpoint, with request and response examples. OpenAPI 3 file to download.", col: W.muted, bg: W.ink },
];
function docCard(p, x, y, w, h, c) {
  const g = G(p, "card: " + c.sub, x, y, w, h, W.panel, { r: 14, stroke: W.line });
  const ib = G(g, "icon", 20, 20, 44, 44, c.bg, { r: 10 }); IC(ib, c.icon, 11, 11, 22, c.col);
  if (c.tag) { const tw = c.tag.length * 7 + 18; const t = G(g, "tag", w - tw - 20, 30, tw, 22, "#142A20", { r: 11 }); TC(t, 0, 0, 22, c.tag, { size: 10.5, weight: 800, color: W.ok, w: tw, align: "center", ls: 0.5 }); }
  T(g, 20, 80, c.sub.toUpperCase(), { size: 11.5, weight: 700, color: W.muted, ls: 0.6 });
  T(g, 20, 100, c.title, { size: 19, weight: 700, color: W.fg, w: w - 40 });
  T(g, 20, 100 + (c.title.length * 10.5 > w - 40 ? 56 : 32), c.body, { size: 14.5, color: W.muted, w: w - 40, lh: 1.5 });
  T(g, 20, h - 38, "Read the guide →", { size: 14.5, weight: 600, color: W.accent });
  return g;
}
function docHeader(b, mobile) {
  const w = b.width; const hd = G(b, "docs header", 0, 0, w, 64, W.bg); R(hd, 0, 63, w, 1, W.line);
  wedge(hd, mobile ? 16 : 40, 16, 32); T(hd, mobile ? 58 : 82, 20, "BLUFOR", { size: 18, weight: 800, color: W.fg }); T(hd, mobile ? 136 : 160, 21, "Docs", { size: 17, color: W.muted });
  if (!mobile) { T(hd, w - 380, 22, "Guides", { size: 15, color: W.fg, weight: 600 }); T(hd, w - 300, 22, "API", { size: 15, color: W.muted }); wBtn(hd, w - 230, 13, "Open the web app", { w: 190, kind: "ghost", h: 38 }); }
  else { const mb = G(hd, "menu", w - 60, 10, 44, 44, null, { r: 8, stroke: W.line }); R(mb, 12, 15, 20, 2, W.fg); R(mb, 12, 21, 20, 2, W.fg); R(mb, 12, 27, 20, 2, W.fg); }
}
