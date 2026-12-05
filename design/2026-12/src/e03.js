// @page 04 · Faction workspace
// E03 Permission denied: a player (or a unit leader) opens a page for Raven staff only. Says why, who to ask, where to go.
const b = board("E03 · No access: roster editing (unit leader) — desktop 1440", 2030, 0, 1440, 900);
pHeader(b, { user: ["VR", "VIPER"] });
const c = G(b, "content", 0, 56, 1440, 844, W.bg);
const k = card(c, 470, 150, 500, 420, { name: "no access card" });
iconTile(k, 32, 32, "lock", W.warn, "#2B2414", 52);
T(k, 32, 104, "Roster editing is for BARON and his co-leaders", { size: 22, weight: 700, color: W.fg, w: 436 });
T(k, 32, 142, "You opened Import players. You are signed in as Dana Ruiz (VIPER), a squad leader in Task Force Raven. You can view Raven's roster; BARON and his co-leaders change it.", { size: 14.5, color: W.muted, w: 436, lh: 1.5 });
T(k, 32, 236, "Want to move yourself? Ask with a change request.", { size: 14.5, color: W.fg, w: 436, lh: 1.5 });
wBtn(k, 32, 280, "View roster", { w: 150 }); wBtn(k, 194, 280, "Request a change", { kind: "ghost", w: 190 });
hr(k, 32, 344, 436); T(k, 32, 362, "Wrong account?", { size: 13.5, color: W.muted }); link(k, 140, 362, "Switch account", { size: 14 });
return b.name;
