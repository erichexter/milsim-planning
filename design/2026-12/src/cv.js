// @page 00 · Cover
// CV Cover: what this file is, the family, the pages.
const b = board("CV · Cover — 1440", 0, 0, 1440, 900);
const c = G(b, "content", 0, 0, 1440, 900, W.bg);
wedge(c, 80, 80, 72);
T(c, 80, 180, "BLUFOR Planning", { size: 56, weight: 800, color: W.fg }); T(c, 80, 252, "Screens · December 2026, revised after the adversarial review · revives Rally Point Zero (milsim-planning)", { size: 18, color: W.muted, w: 1200 });
const fam = [["BLUFOR Planning", "Web · online · before the event", "#18213A", "#7FA6FF"], ["Send to Tracking", "A Tracking game for each side", "#1A2614", LIME], ["BLUFOR Tracking", "Phone + web · works offline · game day", "#142A20", W.ok]];
fam.forEach(([t, s, bg, col], i) => { const k = G(c, "family: " + t, 80 + i * 420, 320, 380, 110, bg, { r: 14, stroke: col, sw: 1 }); T(k, 24, 24, t, { size: 22, weight: 800, color: col }); T(k, 24, 62, s, { size: 14.5, color: W.fg }); if (i < 2) IC(c, "chevRight", 80 + i * 420 + 388, 362, 26, W.muted, 2.4); });
const pages = [["01 · System", "Tokens (WCAG AA), components, RP0 → BLUFOR"], ["02 · Family site + account", "Landing, shared sign-in, errors, staff invite"], ["03 · Organizer home + create event", "My events, states, 4-step wizard, duplicate"], ["04 · Event workspace", "Overview, registration, roster, CSV import, requests, factions & units"], ["05 · Briefing, maps, comms", "Editor, player view, print, maps, embedded map editor, announcements, radio plan"], ["06 · Players", "Sign-up (signed out, signed in), waitlist, my assignment, change request"], ["07 · Send to Tracking", "Check, confirm, scheduled, in Tracking, failure, game day, updates, Tracking side (proposed), API map"], ["08 · Settings + states", "Account, billing, event staff, danger zone, offline, empty states"]];
pages.forEach(([p, d], i) => { const x = 80 + (i % 2) * 640, y = 480 + Math.floor(i / 2) * 64; T(c, x, y, p, { size: 16, weight: 700, color: W.fg }); T(c, x, y + 24, d, { size: 13.5, color: W.muted, w: 600 }); });
T(c, 80, 842, "Source: design/2026-12/src (lib.js = BLUFOR 1.0.2 kit, lib26.js = Planning kit). Exports: design/2026-12/boards. Notes and open questions: design/2026-12/README.md.", { size: 13, color: W.muted, w: 1280 });
return b.name;
