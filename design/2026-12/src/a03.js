// @page 02 · Family site + account
// A03 Sign in on a phone (mobile web).
const b = board("A03 · Sign in or create account — mobile 390", 3080, 2160, 390, 844);
let y = mHeader(b, { signedOut: true });
const c = G(b, "content", 0, y, 390, b.height - y - 82, W.bg);
wedge(c, 20, 32, 44); T(c, 20, 96, "Sign in to BLUFOR", { size: 26, weight: 800, color: W.fg });
T(c, 20, 134, "One account for Planning and Tracking. New or returning: use the email you signed up with.", { size: 15, color: W.muted, w: 350, lh: 1.5 });
wInput(c, 20, 212, "Email", { w: 350, placeholder: "you@example.com" }); wInput(c, 20, 286, "Password", { w: 350, placeholder: "8 characters or more", suffix: "eye" });
link(c, 20, 358, "Forgot password?", { size: 14 });
wBtn(c, 20, 398, "Continue", { w: 350, h: 48 });
T(c, 20, 462, "New email? We make your account when you continue, and show you the email to check first.", { size: 13, color: W.muted, w: 350, lh: 1.45 });
T(c, 20, 512, "By continuing you accept the Terms and Privacy.", { size: 12.5, color: W.muted, w: 350 });
mUrl(b, PLAN_URL + "/sign-in");
return b.name;
