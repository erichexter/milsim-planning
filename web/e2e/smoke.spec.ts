import { expect, test, type Page } from '@playwright/test'

// M0 smoke test against the real Planning image, an nginx edge playing the tunnel, and a fake Tracking.
// BUILD-PLAN 6.3 acceptance: one session across /airsoft and /plan, refresh across tabs, CSP blocks
// an injected inline script.

const BARON = { email: 'ctan@example.com', password: 'raven-baron-2026' }

async function signIn(page: Page, email: string, password: string) {
  await page.goto('/plan/sign-in')
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Continue' }).click()
}

test('the app is served at /plan with the strict CSP and no inline script', async ({ request }) => {
  const res = await request.get('/plan/')
  expect(res.status()).toBe(200)
  const csp = res.headers()['content-security-policy']
  expect(csp).toContain("script-src 'self'")
  expect(csp).not.toContain('unsafe-inline')
  const html = await res.text()
  expect(html).not.toMatch(/<script(?![^>]*\bsrc=)[^>]*>/)
  expect((await request.get('/plan/api/health')).status()).toBe(200)
})

test('CSP blocks an inline script injected into the page', async ({ page }) => {
  const violations: string[] = []
  page.on('console', (m) => {
    if (m.type() === 'error' && /Content Security Policy/i.test(m.text())) violations.push(m.text())
  })
  await page.goto('/plan/sign-in')
  const ran = await page.evaluate(async () => {
    ;(window as unknown as { pwned?: boolean }).pwned = false
    const s = document.createElement('script')
    s.textContent = 'window.pwned = true'
    document.body.appendChild(s)
    const img = document.createElement('div')
    img.innerHTML = '<img src=x onerror="window.pwned = true">'
    document.body.appendChild(img)
    await new Promise((r) => setTimeout(r, 300))
    return (window as unknown as { pwned?: boolean }).pwned
  })
  expect(ran).toBe(false)
  expect(violations.length).toBeGreaterThan(0)
})

test('one session across /plan and /airsoft; signing out of Tracking signs out of Planning', async ({ page }) => {
  await signIn(page, BARON.email, BARON.password)
  await expect(page).toHaveURL(/\/plan\/plans$/)
  await expect(page.getByText('Sides I lead')).toBeVisible()
  await expect(page.getByText('Task Force Raven').first()).toBeVisible()

  await page.goto('/airsoft/')
  await expect(page.getByText(`Signed in as ${BARON.email}`)).toBeVisible()
  await page.getByRole('button', { name: /Sign out/ }).click()

  await page.goto('/plan/plans')
  await expect(page.getByRole('heading', { name: 'Sign in to BLUFOR' })).toBeVisible()
  // Tracking web removed only fc_token; the leftover refresh token must not bring the session back.
  expect(await page.evaluate(() => localStorage.getItem('fc_refresh'))).toBeNull()
})

test('signing out of Planning signs out of Tracking web too', async ({ page }) => {
  await signIn(page, BARON.email, BARON.password)
  await expect(page).toHaveURL(/\/plan\/plans$/)
  await page.getByRole('button', { name: 'Account menu' }).click()
  await page.getByRole('menuitem', { name: 'Sign out of BLUFOR' }).click()
  await expect(page.getByText('You are signed out of BLUFOR Planning and BLUFOR Tracking.')).toBeVisible()
  await page.goto('/airsoft/')
  await expect(page.getByText('Signed out.')).toBeVisible()
})

test('two tabs refreshing at once both stay signed in', async ({ context }) => {
  const one = await context.newPage()
  await signIn(one, BARON.email, BARON.password)
  await expect(one).toHaveURL(/\/plan\/plans$/)
  const before = await one.evaluate(() => localStorage.getItem('fc_token'))

  // Make the token due for refresh, then open a second tab and reload the first at the same time.
  await one.evaluate(() => localStorage.setItem('fc_expires', String(Date.now() + 60_000)))
  const two = await context.newPage()
  await Promise.all([one.reload(), two.goto('/plan/plans')])
  await one.waitForTimeout(1500)

  for (const p of [one, two]) {
    await expect(p.getByRole('heading', { name: 'My plans' })).toBeVisible()
    await expect(p.getByText('Task Force Raven').first()).toBeVisible()
  }
  const after = await one.evaluate(() => localStorage.getItem('fc_token'))
  expect(after).not.toBe(before)
  expect(await two.evaluate(() => localStorage.getItem('fc_token'))).toBe(after)
  // The rotated session still works against the API.
  await two.reload()
  await expect(two.getByText('Task Force Raven').first()).toBeVisible()
})

test('a new account: name, then the 6-digit email code', async ({ page, request }) => {
  const email = `smoke-${Date.now()}@example.com`
  await signIn(page, email, 'smoke-test-password')
  await expect(page.getByRole('heading', { name: 'Account made' })).toBeVisible()
  await expect(page.getByText(`New account for ${email}.`)).toBeVisible()
  await page.getByLabel('Name').fill('Jordan Fry')
  await page.getByRole('button', { name: 'Continue' }).click()

  await expect(page.getByRole('heading', { name: 'Check your email' })).toBeVisible()
  let code = ''
  await expect(async () => {
    const mails = await (await request.get(`/plan/api/dev/outbox?to=${encodeURIComponent(email)}`)).json()
    code = (mails[0]?.text.match(/(\d{3}) (\d{3})/) ?? []).slice(1).join('')
    expect(code).toHaveLength(6)
  }).toPass()
  await page.getByLabel('Digit 1').click()
  await page.keyboard.insertText(code)
  await page.getByRole('button', { name: 'Confirm' }).click()
  await expect(page.getByRole('heading', { name: 'Email confirmed' })).toBeVisible()
  await page.getByRole('button', { name: 'Continue' }).click()
  await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()
})

test('offline: the banner shows and Save turns off', async ({ page, context }) => {
  await signIn(page, BARON.email, BARON.password)
  await expect(page).toHaveURL(/\/plan\/plans$/)
  await page.goto('/plan/settings/account')
  await page.getByLabel('Name').fill('Chris "BARON" Tan')
  await context.setOffline(true)
  await expect(page.getByText(/You are offline. Reconnect to keep editing/)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Save name' })).toBeDisabled()
  await context.setOffline(false)
  await expect(page.getByRole('button', { name: 'Save name' })).toBeEnabled()
})

/* A04 in CI (#979).
 *
 * The wrong-password copy was only covered by e2e/screens.spec.ts, which skips unless
 * SCREENSHOTS_DIR is set and CI does not set it; the lockout copy was covered by vitest alone. A
 * screenshot run nobody triggers is not a test, and a vitest assertion proves the component renders
 * the string, not that a person signing in badly ever sees it.
 *
 * These run in the normal CI pass, against the real stack and the fake Tracking.
 */
test('A04: a wrong password is named, and the account is not revealed as missing', async ({ page }) => {
  await signIn(page, BARON.email, 'not-the-password')

  // Names the account it did not match, so a person who mistyped the EMAIL can see that too.
  await expect(page.getByText(/That password does not match the account for/)).toBeVisible()
  await expect(page.getByText(BARON.email)).toBeVisible()

  // And it offers the way out rather than leaving them to find it.
  await expect(page.getByRole('link', { name: /Forgot password\?/ })).toBeVisible()

  // Still on the sign-in page, with the email kept: retyping it is the thing people give up over.
  await expect(page).toHaveURL(/\/plan\/sign-in/)
  await expect(page.getByLabel('Email')).toHaveValue(BARON.email)
})

/* A SEPARATE ACCOUNT, because locking one out lasts five minutes (Wolf, review of #1115).
 *
 * This test deliberately locks the account it uses. Using BARON would leave every later test in this
 * file signing in as a locked-out person, and the failure would appear in whichever test happened to
 * run next -- a mess to diagnose and nothing to do with that test.
 *
 * ATLAS exists in the fake Tracking and is used nowhere else here. */
const ATLAS = { email: 'jo.park@example.com', password: 'raven-atlas-2026' }

test('A04: too many wrong passwords says how long the pause is', async ({ page }) => {
  /* Tracking locks after five. The copy has to say the number and the duration, because "try again
   * later" is what makes somebody keep trying and get locked out again. */
  /* Each password must be TEN characters or more, or the client refuses it before asking and the
   * failure never reaches Tracking to be counted. That is not a hypothetical: this test failed the
   * first time because "wrong-1" is seven characters, so the new length check swallowed every
   * attempt and nothing ever locked. The two halves of this issue meet here. */
  for (let attempt = 1; attempt <= 6; attempt++) {
    await signIn(page, ATLAS.email, `wrong-password-${attempt}`)
    await expect(page.getByText(/does not match|Sign-in is paused/)).toBeVisible()
  }

  await expect(page.getByText('Sign-in is paused for 5 minutes after 5 wrong passwords.')).toBeVisible()
  await expect(page.getByText('Reset your password to get in now.')).toBeVisible()
})

test('A04: a short password is hinted at, but the server still decides', async ({ page }) => {
  /* The hint shows the rule Tracking enforces (RequiredLength = 10) while they type.
   *
   * It does NOT refuse to send, and that is the point of this test. The same form signs in and
   * creates, so a client-side refusal would lock out any account that predates the rule. I had it
   * refusing until Wolf's review; the assertion that the request still goes is what stops somebody
   * reinstating the refusal as a "fix". */
  let asked = false
  await page.route('**/auth/enter', (route) => { asked = true; return route.continue() })

  await page.goto('/plan/sign-in')
  await page.getByLabel('Email').fill('new.person@example.com')
  await page.getByLabel('Password', { exact: true }).fill('short')

  await expect(page.getByTestId('password-length-hint')).toHaveText(
    'Choose a longer password (at least 10 characters).')

  await page.getByRole('button', { name: 'Continue' }).click()
  await expect
    .poll(() => asked, { message: 'the client must still ask: it is not the one that decides' })
    .toBe(true)
})
