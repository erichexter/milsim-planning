// @page 02 · Family site + account
// A02 New account made: confirm the email (with Undo) and pick a default callsign; then back to where the user came from.
const b = board("A02 · New account: confirm and name — desktop 1440", 1540, 2160, 1440, 900);
pHeader(b, { signedOut: true });
const c = G(b, "content", 0, 56, 1440, 844, W.bg);
const k = card(c, 520, 80, 400, 560, { name: "new account card" });
const ok = G(k, "done", 32, 32, 44, 44, "#142A20", { r: 22 }); IC(ok, "check", 10, 10, 24, W.ok, 3);
T(k, 32, 96, "Account made", { size: 24, weight: 800, color: W.fg });
T(k, 32, 132, "New account for jordan.fry@example.com.", { size: 14.5, color: W.fg, w: 336 }); link(k, 32, 156, "Not you? Undo (for 10 minutes)", { size: 14 });
wInput(k, 32, 204, "Name", { w: 336, value: "Jordan Fry", focus: true, hint: "Players on your side see your name. Your callsign is chosen per event when you sign up." });
wBtn(k, 32, 310, "Continue", { w: 336, h: 46 });
T(k, 32, 372, "Signing up from an event link? You never see this page: the account is made on the sign-up form.", { size: 12.5, color: W.muted, w: 336, lh: 1.5 });
return b.name;
