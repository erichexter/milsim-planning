// @page 08 · Settings + states
// S01 Account (shared BLUFOR account): profile, password, sign-out everywhere, delete (with what happens to events).
const b = board("S01 · Account settings (shared account) — desktop 1440", 0, 0, 1440, 960);
const c = pSettings(b, "Account");
T(c, 48, 32, "Account", { size: 26, weight: 700, color: W.fg });
T(c, 48, 72, "One BLUFOR account for Planning and Tracking. Changes here apply to both.", { size: 14.5, color: W.muted });
const k = card(c, 48, 116, 640, 300, { name: "profile" });
ini(k, 24, 24, "HX", 56); T(k, 96, 30, "Hex", { size: 18, weight: 700, color: W.fg }); T(k, 96, 56, "hex@example.com · member since Apr 2026", { size: 13.5, color: W.muted });
wInput(k, 24, 104, "Name", { w: 290, value: "Eric Hexter" }); wInput(k, 326, 104, "Default callsign", { w: 290, value: "HEX", mono: true });
wInput(k, 24, 180, "Email", { w: 592, value: "hex@example.com", hint: "Changing it sends a confirmation to the new address." });
const pw = card(c, 48, 432, 640, 120, { name: "password" });
T(pw, 24, 20, "Password", { size: 16, weight: 700, color: W.fg }); T(pw, 24, 46, "Last changed Oct 2, 2026", { size: 13.5, color: W.muted });
wBtn(pw, 640 - 24 - 170, 36, "Change password", { kind: "ghost", w: 170 });
const ss = card(c, 48, 568, 640, 120, { name: "sessions" });
T(ss, 24, 20, "Where you are signed in", { size: 16, weight: 700, color: W.fg }); T(ss, 24, 46, "This browser · iPhone (BLUFOR Tracking) · Chrome on Windows", { size: 13.5, color: W.muted, w: 380 });
wBtn(ss, 640 - 24 - 190, 36, "Sign out everywhere", { kind: "ghost", w: 190 });
const dz = card(c, 48, 704, 640, 150, { name: "delete", stroke: "#5A2A26" });
T(dz, 24, 20, "Delete account", { size: 16, weight: 700, color: W.err });
T(dz, 24, 46, "Deletes your profile in Planning and Tracking. You organize 2 upcoming events: give them to a co-organizer first, or they are deleted too.", { size: 13.5, color: W.muted, w: 592, lh: 1.5 });
wBtn(dz, 24, 98, "Delete account…", { kind: "danger", w: 170 });
return b.name;
