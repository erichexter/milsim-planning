// @page 00 · Cover
// CV Cover: what this file is, the family, the pages.
const b = board("CV · Cover — 1440", 0, 0, 1440, 900);
const c = G(b, "content", 0, 0, 1440, 900, W.bg);
wedge(c, 80, 80, 72);
T(c, 80, 180, "BLUFOR Planning", { size: 56, weight: 800, color: W.fg }); T(c, 80, 252, "Screens · December 2026 · built for one faction leader planning their side alone · revives Rally Point Zero", { size: 18, color: W.muted, w: 1200 });
const fam = [["BLUFOR Planning", "Web · online · before the event", "#18213A", "#7FA6FF"], ["Send to Tracking", "Your side's game, ready for the field", "#1A2614", LIME], ["BLUFOR Tracking", "Phone + web · works offline · game day", "#142A20", W.ok]];
fam.forEach(([t, s, bg, col], i) => { const k = G(c, "family: " + t, 80 + i * 420, 320, 380, 110, bg, { r: 14, stroke: col, sw: 1 }); T(k, 24, 24, t, { size: 22, weight: 800, color: col }); T(k, 24, 62, s, { size: 14.5, color: W.fg }); if (i < 2) IC(c, "chevRight", 80 + i * 420 + 388, 362, 26, W.muted, 2.4); });
const pages = [["01 · System", "Tokens (WCAG AA), components, RP0 → BLUFOR"], ["02 · Family site + account", "Landing (\"Run your side like a unit\"), sign-in, staff invite"],
  ["03 · Home + start a plan", "My plans, first run, Plan my side in 3 steps (event, side, ticket export or pasted names), done"], ["04 · Faction workspace", "Raven overview, recruiting, roster, import, requests, units"],
  ["05 · Briefing, maps, comms", "OPORD/SOP, player view, print, Raven's map, announcements, radio"], ["06 · Players", "Join Raven by link, waitlist, my assignment, change request"],
  ["07 · Send to Tracking", "One side's game: check, confirm, scheduled, in Tracking, failure, game day, updates"], ["08 · Settings + states", "Account, billing, Raven co-leaders and permissions, withdraw, states"],
  ["09 · Path B: small-field annual event", "Copy last year's event, event page, sign-up, gate (secondary, after the beta)"], ["10 · Later: promoter listing", "Optional: a promoter lists a big event (not needed by path A)"]];
pages.forEach(([p, d], i) => { const x = 80 + (i % 2) * 640, y = 470 + Math.floor(i / 2) * 68; T(c, x, y, p, { size: 16, weight: 700, color: W.fg }); T(c, x, y + 24, d, { size: 13.5, color: W.muted, w: 600 }); });
T(c, 80, 842, "Source: design/2026-12/src (lib.js = BLUFOR 1.0.2 kit, lib26.js = Planning kit). Exports: design/2026-12/boards. Notes and open questions: design/2026-12/README.md.", { size: 13, color: W.muted, w: 1280 });
return b.name;
