// @page 02 · Family site + account
// A04 Sign-in error set: each server answer gets its own words (same set as Tracking 1.0.3 H02a–H02d, H10d).
const b = board("A04 · Sign-in errors and notices — desktop 1440", 3570, 2160, 1440, 900);
const c = G(b, "content", 0, 0, 1440, 900, W.bg);
T(c, 60, 40, "Sign-in errors and notices", { size: 26, weight: 800, color: W.fg });
T(c, 60, 80, "Shown inside the A01 card, above the email field. One message per server answer; the email stays filled in.", { size: 14.5, color: W.muted });
const set = [["Wrong password", "err", "That password does not match the account for dana.ruiz@example.com.", "Try again or reset it. Your sign-up link is kept.", "Reset password", "401 · existing email"],
  ["Too many tries", "warn", "Sign-in is paused for 15 minutes after 5 wrong passwords.", "Reset your password to get in now.", "Reset password", "LockedOut"],
  ["Email not confirmed", "info", "Confirm your email first. We sent the link to dana.ruiz@example.com.", "Only if the server turns confirmation on.", "Send the link again", "NotAllowed"],
  ["Session ended", "info", "You were signed out (signed in somewhere else or 30 days passed).", "Sign in again; unsaved edits on the page are kept.", "Sign in", "401 · expired token"],
  ["Account deleted", "info", "This account was deleted. You can make a new one with the same email.", "Events you organized stay with your co-organizers.", "Continue", "after DELETE /auth/account"],
  ["No connection", "warn", "BLUFOR could not be reached. Check your connection and try again.", "Planning needs a connection; nothing was sent.", "Try again", "network error"]];
set.forEach(([t, k, m, s, a, code], i) => { const x = 60 + (i % 3) * 448, y = 130 + Math.floor(i / 3) * 360; const cd = card(c, x, y, 432, 336, { name: "error: " + t });
  T(cd, 24, 20, t, { size: 17, weight: 700, color: W.fg }); T(cd, 24, 46, code, { size: 12, color: W.muted, font: MONO });
  wNote(cd, 24, 78, 384, m, { kind: k }); T(cd, 24, 170, s, { size: 13.5, color: W.muted, w: 384, lh: 1.5 });
  wInput(cd, 24, 214, "", { w: 384, value: "dana.ruiz@example.com", h: 38 }); wBtn(cd, 24, 270, a, { kind: "ghost", w: tw(a, 15, 600) + 40 }); });
return b.name;
