// @page 02 · Family site + account
// A01 Sign in to BLUFOR (shared account): one form for new and returning (POST /auth/enter), same as Tracking 1.0.3.
const b = board("A01 · Sign in or create account — desktop 1440", 0, 2160, 1440, 900);
pHeader(b, { signedOut: true });
const c = G(b, "content", 0, 56, 1440, 844, W.bg);
const k = card(c, 520, 80, 400, 580, { name: "sign in card" });
wedge(k, 32, 32, 44); T(k, 32, 96, "Sign in to BLUFOR", { size: 24, weight: 800, color: W.fg });
T(k, 32, 132, "One account for BLUFOR Planning and BLUFOR Tracking. New or returning: use the email you signed up with.", { size: 14, color: W.muted, w: 336, lh: 1.5 });
wInput(k, 32, 216, "Email", { w: 336, value: "dana.ruiz@example.com" }); wInput(k, 32, 290, "Password", { w: 336, value: "••••••••••", suffix: "eye", focus: true });
link(k, 32, 360, "Forgot password?", { size: 13.5 });
wBtn(k, 32, 400, "Continue", { w: 336, h: 46 });
T(k, 32, 462, "New email? We make your account, then send a 6-digit code. You confirm it before you can join a side or take a role.", { size: 12.5, color: W.muted, w: 336, lh: 1.5 });
hr(k, 32, 514, 336); T(k, 32, 530, "By continuing you accept the Terms and Privacy.", { size: 12, color: W.muted, w: 336 });
T(c, 520, 684, "Signing in on blufor.hexception.com/plan also signs you in to the Tracking web app (same account, same session).", { size: 13, color: W.muted, w: 400, lh: 1.5, align: "center" });
return b.name;
