// @page 08 · Settings + states
// S01 Account (shared BLUFOR account). Name only: Tracking accounts have a display name, callsigns are per game
// (M12). No device list (Tracking has none, claim 25). One deletion rule in both products (M14): each owned event or
// game goes to the highest-ranking other member, else it is deleted (Tracking EventDeletion.cs:18-40).
const b = board("S01 · Account settings (shared account) — desktop 1440", 0, 0, 1440, 960);
const c = pSettings(b, "Account");
T(c, 48, 32, "Account", { size: 26, weight: 700, color: W.fg });
T(c, 48, 72, "One BLUFOR account for Planning and Tracking. Changes here apply to both.", { size: 14.5, color: W.muted });
const k = card(c, 48, 116, 640, 276, { name: "profile" });
ini(k, 24, 24, "BA", 56); T(k, 96, 30, "Chris Tan", { size: 18, weight: 700, color: W.fg }); T(k, 96, 56, "ctan@example.com · member since Apr 2026", { size: 13.5, color: W.muted });
wInput(k, 24, 104, "Name", { w: 592, value: "Chris Tan", hint: "Players on your side see it. Callsigns are set per event." });
wInput(k, 24, 200, "Email", { w: 592, value: "ctan@example.com" });
const pw = card(c, 48, 408, 640, 100, { name: "password" });
T(pw, 24, 20, "Password", { size: 16, weight: 700, color: W.fg }); T(pw, 24, 46, "Last changed Oct 2, 2026", { size: 13.5, color: W.muted });
wBtn(pw, 640 - 24 - 170, 30, "Change password", { kind: "ghost", w: 170 });
const dz = card(c, 48, 524, 640, 330, { name: "delete", stroke: "#5A2A26" });
T(dz, 24, 20, "Delete account", { size: 16, weight: 700, color: W.err });
T(dz, 24, 46, "Deletes your account in Planning and Tracking. What happens to what you own:", { size: 13.5, color: W.muted, w: 592 });
[["Raven's plan for OP: KESTREL RIDGE (Planning)", "Goes to ATLAS (Jo Park), co-leader; the scheduled send moves to her account"], ["OP: KESTREL RIDGE · Raven (Tracking)", "Goes to ATLAS, Faction leader there"], ["Raven's plan for OP: COLD STEEL (draft)", "No co-leader: deleted"]].forEach(([e, r], i) => { const ry = 82 + i * 52;
  T(dz, 24, ry, e, { size: 14, weight: 600, color: W.fg, w: 592 }); T(dz, 24, ry + 21, r, { size: 13, color: r.includes("deleted") ? W.warn : W.muted }); });
T(dz, 24, 244, "To keep a plan, add a co-leader first.", { size: 13.5, color: W.fg });
wBtn(dz, 24, 274, "Delete account…", { kind: "danger", w: 170 });
return b.name;
