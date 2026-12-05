// @page 05 · Briefing, maps, comms
// B01 Briefing editor: sections with audience (all / one faction / leaders), rich text, attachments, publish with notify.
const b = board("B01 · Briefing editor — desktop 1440", 0, 0, 1440, 1000);
pHeader(b);
const c = pSide(b, "Briefing");
pTitle(c, "Briefing", null);
T(c, 40, 72, "Players read this on the web before the event. Sections marked “In Tracking” also go to BLUFOR Tracking at go-live.", { size: 14.5, color: W.muted });
wBtn(c, 1152 - 160, 30, "Preview as…", { kind: "ghost", w: 160, icon: "eye" });
// section list
const L = card(c, 40, 116, 300, 800, { name: "sections", fill: W.bg });
T(L, 16, 16, "Sections", { size: 15, weight: 700, color: W.fg }); rlink(L, 284, 16, "+ Add", { size: 13.5 });
BRIEF.forEach(([t, aud, st], i) => { const on = t === "Mission"; const r = G(L, "section: " + t, 8, 48 + i * 62, 284, 56, on ? W.panel : null, { r: 8, stroke: on ? W.accent : null, sw: on ? 1.5 : 1 });
  IC(r, "grip", 6, 18, 18, "#4A5060", 3); T(r, 30, 9, t, { size: 14, weight: 600, color: W.fg, w: 200 });
  T(r, 30, 31, aud, { size: 12, color: aud === "All players" ? W.muted : aud.includes("Red") ? FX.redFg : FX.bluFg });
  if (st === "edit") chip(r, 284 - 12 - 88, 17, "Unsaved", "warn", { w: 80, size: 10, h: 20 }); if (st === "draft") chip(r, 284 - 12 - 66, 17, "Draft", "draft", { w: 58, size: 10, h: 20 }); });
// editor
const ex = 356, ew = 520;
const ed = card(c, ex, 116, ew, 800, { name: "editor" });
wInput(ed, 20, 18, "Section title", { w: ew - 40, value: "Mission" });
const tb = G(ed, "toolbar", 20, 92, ew - 40, 40, W.ink, { r: 8, stroke: W.line });
["heading", "bold", "list", "link", "image", "file"].forEach((ic, i) => IC(tb, ic, 12 + i * 40, 10, 20, W.muted));
T(tb, ew - 40 - 150, 11, "Write · Preview", { size: 13, weight: 600, color: W.muted });
const body = G(ed, "body (rich text)", 20, 144, ew - 40, 470, W.panel, { r: 8, stroke: W.focus, sw: 2 });
T(body, 16, 14, "Task Force Raven", { size: 17, weight: 700, color: W.fg });
T(body, 16, 44, "Hold Kestrel Ridge (OBJ HAMMER) from 09:00 Saturday until ENDEX Sunday 13:00. Deny Red Cell use of the ridge road.", { size: 14, color: W.fg, w: ew - 72, lh: 1.55 });
T(body, 16, 112, "Red Cell", { size: 17, weight: 700, color: W.fg });
T(body, 16, 142, "Take and hold the town (OBJ ANVIL). Capture 2 of the 3 radio relays (CP1–CP3) before Saturday 18:00.", { size: 14, color: W.fg, w: ew - 72, lh: 1.55 });
T(body, 16, 210, "Scoring", { size: 17, weight: 700, color: W.fg });
["Each relay held at the top of the hour: 1 point", "OBJ held at ENDEX: 10 points", "Marshals decide ties"].forEach((l, i) => T(body, 16, 240 + i * 24, "•  " + l, { size: 14, color: W.fg, w: ew - 72 }));
R(body, 16 + tw("Marshals decide ties", 14) + 18, 312, 2, 20, W.accent, { name: "caret" });
T(ed, 20, 630, "Attachments", { size: 14, weight: 700, color: W.fg });
const att = G(ed, "attachment", 20, 656, ew - 40, 48, W.ink, { r: 8, stroke: W.line }); IC(att, "file", 12, 14, 20, W.muted); TC(att, 42, 0, 48, "Scoring-sheet.pdf · 220 KB", { size: 13.5, color: W.fg }); rlink(att, ew - 56, 15, "Remove", { size: 13, color: W.err });
T(ed, 20, 722, "Drop PDF or images here, up to 25 MB each", { size: 13, color: W.muted });
// settings
const sx = ex + ew + 16, sw = 1152 - sx;
const st = card(c, sx, 116, sw, 470, { name: "section settings" });
T(st, 20, 18, "Who can read this section", { size: 15, weight: 700, color: W.fg });
[["All players", true], ["Task Force Raven only", false], ["Red Cell only", false], ["Leaders only", false]].forEach(([t, on], i) => { radio(st, 20, 52 + i * 34, on); T(st, 50, 52 + i * 34, t, { size: 14, color: W.fg }); });
hr(st, 20, 196, sw - 40);
T(st, 20, 214, "BLUFOR Tracking", { size: 15, weight: 700, color: W.fg });
toggle(st, 20, 246, true); T(st, 72, 244, "In Tracking at go-live", { size: 14, weight: 600, color: W.fg }); T(st, 72, 266, "Becomes a pinned order in the Orders tab, readable offline in the field.", { size: 13, color: W.muted, w: sw - 92, lh: 1.4 });
hr(st, 20, 330, sw - 40);
T(st, 20, 348, "Last published Dec 3 by Hex", { size: 13, color: W.muted }); link(st, 20, 372, "History (4 versions)", { size: 13.5 });
const pb = card(c, sx, 602, sw, 314, { name: "publish" });
chip(pb, 20, 20, "Unsaved changes", "warn", { dot: true });
T(pb, 20, 56, "Players see the last published version until you publish.", { size: 13.5, color: W.muted, w: sw - 40, lh: 1.45 });
wCheck(pb, 20, 110, true, "Email the readers", { w: sw - 40 });
T(pb, 50, 136, "298 players can read this section", { size: 12.5, color: W.muted });
wBtn(pb, 20, 178, "Publish changes", { w: sw - 40 }); wBtn(pb, 20, 228, "Save draft", { w: sw - 40, kind: "ghost" });
return b.name;
