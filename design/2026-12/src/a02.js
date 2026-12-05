// @page 02 · Family site + account
// A02 New account made: confirm the email (with Undo) and pick a default callsign; then back to where the user came from.
const b = board("A02 · New account: confirm and callsign — desktop 1440", 1540, 2160, 1440, 900);
pHeader(b, { signedOut: true });
const c = G(b, "content", 0, 56, 1440, 844, W.bg);
const k = card(c, 520, 80, 400, 560, { name: "new account card" });
const ok = G(k, "done", 32, 32, 44, 44, "#142A20", { r: 22 }); IC(ok, "check", 10, 10, 24, W.ok, 3);
T(k, 32, 96, "Account made", { size: 24, weight: 800, color: W.fg });
T(k, 32, 132, "New account for jordan.fry@example.com.", { size: 14.5, color: W.fg, w: 336 }); link(k, 32, 156, "Not you? Undo", { size: 14 });
wInput(k, 32, 204, "Callsign", { w: 336, value: "WOLF", mono: true, focus: true, hint: "Your default on every event, in Planning and Tracking. 2–16 letters or numbers." });
wInput(k, 32, 310, "Name", { w: 336, value: "Jordan Fry", hint: "Organizers and your squad see it." });
wBtn(k, 32, 412, "Continue to sign-up", { w: 336, h: 46 });
T(k, 32, 474, "You came from the OP: KESTREL RIDGE sign-up link; we take you back there.", { size: 12.5, color: W.muted, w: 336, lh: 1.5 });
return b.name;
