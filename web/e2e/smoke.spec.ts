import { execFileSync } from 'node:child_process'
import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'
import { ATLAS, BARON, VIPER } from './fixture'

// M0 smoke test against the real Planning image, an nginx edge playing the tunnel, and a fake Tracking.
// BUILD-PLAN 6.3 acceptance: one session across /airsoft and /plan, refresh across tabs, CSP blocks
// an injected inline script.



/** Fills the sign-in form and presses Continue. It does NOT wait for a session: the A04 tests use it
 * for wrong passwords, where no token ever comes. */
async function submitSignIn(page: Page, email: string, password: string) {
  await page.goto('/plan/sign-in')
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Continue' }).click()
}

async function signIn(page: Page, email: string, password: string) {
  await submitSignIn(page, email, password)
  /* Wait until the sign-in has stored the token. Without this the next page.goto aborts the in-flight
   * POST /auth/enter (ERR_ABORTED in the CI trace for #1197), the page has no session and lands back on
   * the sign-in form, and "My plans" never shows. It is a race in the test, not in the app. */
  await page.waitForFunction(() => !!window.localStorage.getItem('fc_token'))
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

  /* A BRAND-NEW ACCOUNT LANDS ON O02, not on the list (#992).
   *
   * This asserted the "My plans" heading and passed for months. It was passing by accident. The
   * first-run check needs the plans query to have RESOLVED -- `data !== undefined` -- so while it
   * is still loading the page shows the list chrome, heading and all. The old assertion was
   * racing that window, and it won on master and lost on a branch that shifted the timing by a
   * few milliseconds.
   *
   * O02 is the right screen here: no plans, so nothing to title and nothing to filter. */
  await expect(page.getByTestId('first-run')).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Run your side like a unit' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'My plans' })).toHaveCount(0)
})

/* C01 TO C04, TIMED (#1008): "New user, no other account on BLUFOR: O02 to a live Raven link in
 * under 5 minutes."
 *
 * WHAT THIS CAN AND CANNOT PROVE. A script is far faster than a person, so a pass here does not
 * say a human finishes in five minutes. It says every step exists, none is slow, and the link at
 * the end is really live. The number is recorded, so a step that quietly gets slower shows up
 * as a rising figure long before it crosses the line.
 *
 * It starts the clock at O02, not at sign-up: the criterion names O02. */
test('first run: O02 to a live Raven link, timed (#1008)', async ({ page, request }) => {
  test.setTimeout(330_000)

  const email = `first-run-${Date.now()}@example.com`
  await signIn(page, email, 'smoke-test-password')
  await expect(page.getByRole('heading', { name: 'Account made' })).toBeVisible()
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

  await expect(page.getByTestId('first-run')).toBeVisible()
  const started = Date.now()

  // O02 -> C01
  await page.getByRole('button', { name: 'Plan my side' }).click()
  await expect(page.getByTestId('plan-step-event')).toBeVisible()
  await page.getByLabel(/^Event name/).fill('OP: FIRST RUN')
  await page.getByLabel(/^Game starts/).fill('2099-04-18')
  await page.getByLabel(/^Field/).fill('Kestrel Ranch, Dripping Springs, TX')
  await page.getByRole('button', { name: 'Next: your side' }).click()

  // C02
  await expect(page.getByTestId('plan-step-side')).toBeVisible()
  await page.getByLabel(/^Side name/).fill('Task Force Raven')
  await page.getByLabel(/^Short name/).fill('Raven')
  await page.getByLabel(/^Cap/).fill('200')
  await page.getByRole('button', { name: 'Next: your people' }).click()

  // C03, with nobody to import: a leader who has no list yet must still get a link.
  await page.getByRole('button', { name: 'Create Raven' }).click()

  // C04, with a link that is really live: the page says so AND the join page it points at answers.
  await expect(page.getByRole('heading', { name: 'Raven is ready' })).toBeVisible()
  const shown = await page.getByTestId('ready-url').innerText()
  expect(shown, 'C04 must show a join link').toContain('/plan/join/')
  await expect(page.getByTestId('ready-summary')).toContainText('your link is live')

  const slug = shown.split('/plan/join/')[1]
  const join = await request.get(`/plan/api/join/${slug}`)
  expect(join.status(), 'the link C04 shows must open a real join page').toBe(200)

  const seconds = (Date.now() - started) / 1000
  test.info().annotations.push({ type: 'first-run seconds', description: seconds.toFixed(1) })
  console.log(`first run, O02 to a live link: ${seconds.toFixed(1)} s`)
  expect(seconds, 'O02 to a live link took longer than five minutes').toBeLessThan(300)
})


/* The control for the test above. Without it, "a new account sees O02" is satisfied by a page that
 * shows O02 to EVERYBODY, and the list would be gone for every faction leader. */
test('an account with a plan still lands on My plans, not on the first run', async ({ page }) => {
  await signIn(page, BARON.email, BARON.password)

  await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()
  await expect(page.getByTestId('first-run')).toHaveCount(0)
  await expect(page.getByRole('heading', { name: /^Sides I lead · \d+$/ })).toBeVisible()
})

/* #1133: HOLD the plans request open and read the page, as the issue measured it. A new account must see
 * O02 and never the "My plans" heading or the tabs; an account with plans must see O04 with them. */
async function holdPlans(page: import('@playwright/test').Page) {
  let release: () => void = () => {}
  const gate = new Promise<void>((r) => { release = r })
  let held = 0
  await page.route('**/plan/api/plans', async (route) => {
    if (route.request().method() !== 'GET') return route.continue()
    held++
    await gate
    await route.continue()
  })
  return { release, held: () => held }
}

test('a new account never sees the My plans heading or tabs while the plans load (#1133)', async ({ page, request }) => {
  const email = `no-flash-${Date.now()}@example.com`
  const plans = await holdPlans(page)
  await signIn(page, email, 'smoke-test-password')
  await expect(page.getByRole('heading', { name: 'Account made' })).toBeVisible()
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

  // The plans request is held now. O02 must already be up, and the list chrome must never have been.
  await expect(page.getByTestId('first-run')).toBeVisible()
  expect(plans.held()).toBeGreaterThan(0)
  await expect(page.getByRole('heading', { name: 'My plans' })).toHaveCount(0)
  await expect(page.getByRole('tab')).toHaveCount(0)
  plans.release()
  await expect(page.getByTestId('first-run')).toBeVisible()
  await expect(page.getByRole('heading', { name: 'My plans' })).toHaveCount(0)
})

/* The control: an account with plans, same held request, still gets O04 and not O02. */
test('an account with plans sees O04 while the plans load (#1133)', async ({ page }) => {
  const plans = await holdPlans(page)
  await signIn(page, BARON.email, BARON.password)

  await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()
  await expect(page.getByLabel('Loading your plans')).toBeVisible()
  expect(plans.held()).toBeGreaterThan(0)
  await expect(page.getByTestId('first-run')).toHaveCount(0)
  plans.release()
  await expect(page.getByRole('heading', { name: /^Sides I lead · \d+$/ })).toBeVisible()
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
  await submitSignIn(page, BARON.email, 'not-the-password')

  // Names the account it did not match, so a person who mistyped the EMAIL can see that too.
  await expect(page.getByText(/That password does not match the account for/)).toBeVisible()
  await expect(page.getByText(BARON.email)).toBeVisible()

  // And it offers the way out rather than leaving them to find it.
  await expect(page.getByRole('link', { name: /Forgot password\?/ })).toBeVisible()

  // Still on the sign-in page, with the email kept: retyping it is the thing people give up over.
  await expect(page).toHaveURL(/\/plan\/sign-in/)
  await expect(page.getByLabel('Email')).toHaveValue(BARON.email)
})


test('A04: too many wrong passwords says how long the pause is', async ({ page }) => {
  /* Tracking locks after five. The copy has to say the number and the duration, because "try again
   * later" is what makes somebody keep trying and get locked out again. */
  /* Each password must be TEN characters or more, or the client refuses it before asking and the
   * failure never reaches Tracking to be counted. That is not a hypothetical: this test failed the
   * first time because "wrong-1" is seven characters, so the new length check swallowed every
   * attempt and nothing ever locked. The two halves of this issue meet here. */
  for (let attempt = 1; attempt <= 6; attempt++) {
    await submitSignIn(page, ATLAS.email, `wrong-password-${attempt}`)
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

/* The print theme (#976).
 *
 * The app is dark and has no light theme -- deliberate: it is used outdoors at night, and a light
 * mode nobody asked for is a second set of AA contrast ratios to keep forever. Paper is the one
 * place dark loses: a roster printed from the dark theme is a solid block of ink, unreadable on a
 * field table and hard on a cartridge.
 *
 * I first wrote this as a vitest check that parsed index.css for tokens. It was worthless: Vite
 * hands CSS back from a ?raw glob as an EMPTY STRING, so the parse found nothing and every
 * assertion passed. Only a "did I read anything at all" guard caught it.
 *
 * So it is checked here, against computed style in a real browser with print media emulated -- a
 * stronger claim than reading the stylesheet, because a token I forgot shows up as a dark computed
 * background, which parsing the source could never tell me. It found two on the first run, and the
 * sweep below then found thirteen literal hex values that had bypassed the tokens entirely.
 *
 * The page gives back colour STRINGS and the lightness is worked out here, rather than running the
 * arithmetic inside the browser: one implementation, and no regexes smuggled through a template
 * literal.
 */

/* Not everything is rgb(). Chrome returns oklab() for a colour built with an alpha modifier, and
 * the first run called the near-white header "dark" because it read oklab's L, a and b as red,
 * green and blue. oklab's first component IS perceptual lightness, 0 to 1 -- no conversion needed,
 * it only has to stay out of the sRGB formula. */
function lightness(css: string): number {
  const nums = (css.match(/-?\d*\.?\d+/g) ?? []).map(Number)
  if (css.startsWith('oklab(') || css.startsWith('oklch(')) return nums[0] ?? 1
  const [r = 0, g = 0, b = 0] = nums
  return (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255
}

const bodyColors = (page: Page) =>
  page.evaluate(() => {
    const s = getComputedStyle(document.body)
    return { bg: s.backgroundColor, fg: s.color }
  })

/* Visible text and the colour it is drawn in. Used to catch the other half of dropping fills:
 * text that was light only because it sat on a dark one. */
const textColors = (page: Page) =>
  page.evaluate(() =>
    Array.from(document.querySelectorAll('body *'))
      .map((el) => {
        const s = getComputedStyle(el)
        if (s.display === 'none' || s.visibility === 'hidden') return null
        const own = Array.from(el.childNodes).some((n) => n.nodeType === 3 && (n.textContent ?? '').trim().length > 0)
        if (!own) return null
        return { what: `${el.tagName.toLowerCase()} "${(el.textContent ?? '').trim().slice(0, 28)}"`, fg: s.color }
      })
      .filter((x): x is { what: string; fg: string } => x !== null),
  )

const surfaceColors = (page: Page) =>
  page.evaluate(() =>
    Array.from(document.querySelectorAll('body *'))
      .map((el) => {
        const s = getComputedStyle(el)
        if (s.display === 'none' || s.visibility === 'hidden') return null
        const bg = s.backgroundColor
        if (!bg || bg === 'rgba(0, 0, 0, 0)' || bg === 'transparent') return null
        return { what: `${el.tagName.toLowerCase()} [${String(el.className).slice(0, 44)}]`, bg }
      })
      .filter((x): x is { what: string; bg: string } => x !== null),
  )

test('print: the page goes light, and nothing is left dark on paper', async ({ page }) => {
  /* The gallery, because it is every control the shell has. A page that happens to use four of
   * them would pass while the rest print black. */
  await page.goto('/plan/gallery')
  await expect(page.getByTestId('gallery')).toBeVisible()

  const screen = await bodyColors(page)
  expect(lightness(screen.bg), 'the screen theme must be dark').toBeLessThan(0.3)
  expect(lightness(screen.fg), 'screen text must be light').toBeGreaterThan(0.6)

  /* Measure the page on SCREEN first. This is the guard: it proves the sweep is walking a real
   * page full of dark filled surfaces, so that finding none of them on paper afterwards means the
   * print rules did the work -- not that the sweep was looking at an empty document. */
  const onScreen = await surfaceColors(page)
  const darkOnScreen = onScreen.filter((x) => lightness(x.bg) < 0.6)
  expect(darkOnScreen.length, 'the gallery must have dark filled surfaces to begin with').toBeGreaterThan(10)

  await page.emulateMedia({ media: 'print' })

  /* Let the transitions land before measuring.
   *
   * The controls carry `transition-colors`, so switching to print starts an animation and
   * getComputedStyle hands back whatever frame it is on. That is not theoretical: this test read
   * `rgba(47, 107, 235, 0.97)` -- the dark blue, 3% of the way to transparent -- and reported the
   * print theme broken when it was working. A measurement taken while the thing is still moving is
   * not a measurement. */
  await page.waitForFunction(() => {
    const btn = document.querySelector('button')
    if (!btn) return true
    const bg = getComputedStyle(btn).backgroundColor
    return bg === 'rgba(0, 0, 0, 0)' || bg === 'transparent'
  }, undefined, { timeout: 5_000 })

  const paper = await bodyColors(page)
  expect(lightness(paper.bg), 'printing must put ink on white, not white on ink').toBeGreaterThan(0.9)
  expect(lightness(paper.fg), 'printed text must be dark').toBeLessThan(0.3)

  /* And on paper none of them is left. Every fill is dropped rather than recoloured, because
   * browsers do not print background colours unless the reader turns on "Background graphics" --
   * so a print design that recolours filled surfaces looks right in preview and comes out as bare
   * text with no structure. Borders survive that; fills do not. */
  const onPaper = await surfaceColors(page)
  const stillDark = onPaper.filter((x) => lightness(x.bg) < 0.6).map((x) => `${x.what} -> ${x.bg}`)
  expect(stillDark, 'these print as dark blocks on white paper').toEqual([])

  /* The other half, and the one the background sweep is blind to. Text that was light only because
   * it sat on a dark fill is white on white once the fill is dropped: the primary button vanished
   * from the printed page entirely, and every background assertion above still passed. */
  const text = await textColors(page)
  expect(text.length, 'there must be text to check').toBeGreaterThan(10)
  const invisible = text.filter((t) => lightness(t.fg) > 0.75).map((t) => `${t.what} -> ${t.fg}`)
  expect(invisible, 'this text is near-white on white paper, so it does not print at all').toEqual([])
})

/* M01/M02: every link on the landing page must reach a screen that M1 ships (#991).
 *
 * A landing page is the one screen a stranger sees first, and a link from it into a 404 is worse
 * than a missing feature: it says the product is half-built before they have tried it. That is
 * easy to get wrong here because the board DRAWS links that M1 has no screen for -- the
 * small-fields line is one, and the board's footer carries Docs, Privacy and Terms.
 *
 * So this walks what the page actually renders rather than a list I would have to keep in step
 * with it. A link added later is checked without anybody remembering to add it here.
 */
test('M01: every link on the landing page goes somewhere a stranger can use', async ({ page }) => {
  /* The criterion is "every M1 board links only to M1 screens", and the failure it is really
   * about is not a 404. Unknown paths and the signed-in pages both sit inside the app shell, so a
   * signed-out visitor following a bad link from the landing page is BOUNCED TO SIGN-IN -- which
   * looks like the link needed an account, not like the page is missing.
   *
   * That is how the footer's "Support → /plan/help" got through my own review: it resolves, it
   * does not 404, and it is useless to the one person reading a landing page.
   *
   * So the check is: an internal link must leave a signed-out visitor somewhere they can use,
   * unless it is deliberately a sign-in link.
   */
  const landedOnSignIn = () => /\/sign-in/.test(new URL(page.url()).pathname)

  // Prove the detector works before trusting a clean result. An earlier version of this test
  // matched the string "That page does not exist" while the app says "This", so it could never
  // fail -- I found that only by pointing a link at a missing page and watching it pass.
  await page.goto('/plan/definitely-not-a-real-page')
  await expect
    .poll(landedOnSignIn, { message: 'the detector cannot see a bounce, so this test proves nothing' })
    .toBe(true)

  await page.goto('/plan/')
  await expect(page.getByTestId('landing')).toBeVisible()

  const hrefs = await page.evaluate(() =>
    Array.from(document.querySelectorAll('a[href]'))
      .map((a) => a.getAttribute('href') ?? '')
      .filter((h) => h.length > 0),
  )
  expect(hrefs.length, 'the landing page must actually have links to check').toBeGreaterThan(6)

  // mailto: goes nowhere in this app by design. Everything internal must be usable signed out.
  const internal = [...new Set(hrefs.filter((h) => h.startsWith('/')))]
  expect(internal.length, 'there must be internal links to follow').toBeGreaterThanOrEqual(3)
  // Anchored on the one link the page exists for, rather than only on a count that would still
  // pass if the page lost its call to action and kept its chrome.
  expect(internal.some((h) => h.includes('/sign-in')), 'the landing page must offer sign-in').toBe(true)

  const dead: string[] = []
  for (const href of internal) {
    await page.goto(href)
    await page.waitForLoadState('networkidle')
    const meantForSignIn = /sign-in/.test(href)
    if (!meantForSignIn && landedOnSignIn()) dead.push(href)
  }

  expect(
    dead,
    'these bounce a signed-out visitor to sign-in, so a stranger reading the landing page hits a ' +
      'wall rather than the thing the link promised',
  ).toEqual([])

  /* The policies are absolute URLs on the marketing site, so this cannot follow them from a CI box
   * with no outbound network -- and a test that quietly skips them is how a dead policy link ships.
   * What it CAN insist on is that they are there, and https. The 200s were checked by hand before
   * they went in; anything more belongs in a link checker that is allowed to reach the internet. */
  const external = hrefs.filter((h) => h.startsWith('http'))
  expect(
    external.filter((h) => /privacy|terms/i.test(h)).length,
    'the footer must link the BLUFOR privacy policy and terms',
  ).toBe(2)
  expect(external.every((h) => h.startsWith('https://')), 'every external link must be https').toBe(true)
})

/* X01 extension (#1013): a draft survives, and comes back after a reload.
 *
 * The promise on the board is "Your text is kept on this device, even if the tab closes". Offline
 * is exactly when that matters: Save is off, so the only copy of what somebody typed is the one in
 * the browser.
 *
 * NOTE ON "RELOAD WHILE OFFLINE". Planning is online only and ships no service worker, so a reload
 * with no network cannot load the app at all -- the browser shows its own error page. My first
 * version of this test tried it and got ERR_INTERNET_DISCONNECTED, which is the product working as
 * designed, not a bug.
 *
 * So this tests what actually happens to a person: they lose signal, they keep typing, and their
 * text is still there when the app comes back. Both halves are asserted -- that the draft reaches
 * the device WHILE offline, and that it is restored after the reload.
 */
test('X01: a draft typed offline is kept, and comes back after a reload', async ({ page, context }) => {
  await signIn(page, BARON.email, BARON.password)
  await expect(page.getByText('Sides I lead')).toBeVisible()
  await page.goto('/plan/settings/account')

  const typed = 'Chris Tan (BARON, offline draft)'
  await page.getByLabel('Name').fill(typed)
  await context.setOffline(true)
  await expect(page.getByText(/You are offline/)).toBeVisible()

  // The draft must be on the device WHILE offline. That is the half that matters if the tab dies.
  await expect
    .poll(() => page.evaluate(() => localStorage.getItem('blufor_draft:account.name')), {
      message: 'the draft must reach the device while offline, not when the network returns',
    })
    .toBe(typed)

  await context.setOffline(false)
  await page.reload()

  await expect(page.getByLabel('Name'), 'the typed name must come back after the reload').toHaveValue(typed)

  // Leave nothing behind for the next test in this file.
  await page.evaluate(() => localStorage.removeItem('blufor_draft:account.name'))
})

/* X01, M2 review M1: the offline banner is ON TOP of an open "Leave without saving?" dialog.
 *
 * That dialog is a native modal <dialog>. It and its ::backdrop are in the browser's top layer, and no
 * z-index on the page can paint above it. So the page banner sat under the backdrop at 3.48:1. Only a
 * real browser has a top layer, so this test is here and not in vitest.
 *
 * It asks the browser what is painted at the centre of the banner. Under the backdrop the answer is the
 * <dialog> (the backdrop hit-tests as the dialog), not the banner. Then it measures the contrast of the
 * element that is on top. The 4.5:1 floor is WCAG 1.4.3 for the 14-px text.
 */
test('X01: the offline banner is on top of an open dialog, and readable', async ({ page, context }) => {
  await signIn(page, BARON.email, BARON.password)
  await expect(page.getByText('Sides I lead')).toBeVisible()
  await page.goto('/plan/settings/account')
  await page.getByLabel('Name').fill('Chris Tan (BARON, leave test)')
  await context.setOffline(true)
  const pageBanner = page.getByText(/You are offline. Reconnect to keep editing/).first()
  await expect(pageBanner).toBeVisible()
  const box = (await pageBanner.boundingBox())!

  // What is painted at the banner's centre, and its contrast. The probe runs in the page.
  const probe = () => page.evaluate(([x, y]) => {
    const hit = document.elementFromPoint(x, y)
    const status = hit?.closest('[role="status"]') as HTMLElement | null
    if (!status) return { hit: hit?.tagName ?? null, text: null, ratio: 0 }
    const rgb = (c: string) => (c.match(/[\d.]+/g) ?? []).slice(0, 3).map(Number)
    const lum = (c: string) => {
      const [r, g, b] = rgb(c).map((v) => { const s = v / 255; return s <= 0.03928 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4 })
      return 0.2126 * r + 0.7152 * g + 0.0722 * b
    }
    const text = status.querySelector('span') as HTMLElement
    const a = lum(getComputedStyle(text).color), b = lum(getComputedStyle(status).backgroundColor)
    return { hit: hit!.tagName, text: status.textContent, ratio: (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05) }
  }, [box.x + box.width / 2, box.y + box.height / 2] as [number, number])

  // Control: with no dialog open, the probe finds the banner at full contrast.
  const before = await probe()
  expect(before.text, `with no dialog the probe must find the banner; it found <${before.hit}>`).toMatch(/You are offline/)
  expect(before.ratio).toBeGreaterThanOrEqual(4.5)

  await page.getByRole('link', { name: 'My plans' }).click()
  await expect(page.getByText('Leave without saving?')).toBeVisible()
  const onTop = await probe()
  expect(onTop.text, `the banner must be painted on top of the dialog backdrop; the top element was <${onTop.hit}>`).toMatch(/You are offline/)
  expect(onTop.ratio, 'banner text contrast on top of the open dialog').toBeGreaterThanOrEqual(4.5)

  await page.getByRole('button', { name: 'Stay on page' }).click()
  await context.setOffline(false)
  await page.evaluate(() => localStorage.removeItem('blufor_draft:account.name'))
})

/* MP2, the map editor (#1028): a draw test against the real stack. It draws the AO with the
 * vendored Tracking editor, places a point, and reads both back through Planning's API, so the
 * editor, the adapter, the CSP and the tables are all in the path. Tiles may not load in CI (they
 * come from tiles.hexception.com); drawing does not need them. */
test.describe('MP2 draw', () => {
  test.use({ viewport: { width: 1440, height: 900 } })

  test('draws the AO and places a point, and both are saved', async ({ page }) => {
    const cspErrors: string[] = []
    page.on('console', (m) => { if (/Content Security Policy|Refused to/i.test(m.text())) cspErrors.push(m.text()) })

    await signIn(page, BARON.email, BARON.password)
    await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()
    const planId = await page.evaluate(async () => {
      const token = window.localStorage.getItem('fc_token')
      const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
      const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
      return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? null
    })
    expect(planId, 'BARON leads Raven in the fixture').not.toBeNull()
    const read = (path: string) =>
      page.evaluate(async (url) => {
        const token = window.localStorage.getItem('fc_token')
        return (await (await fetch(url, { headers: { Authorization: `Bearer ${token}` } })).json()) as Record<string, unknown>
      }, `/plan/api/plans/${planId}/map/${path}`)
    const poisBefore = ((await read('pois')).pois as unknown[]).length

    await page.goto(`/plan/plans/${planId}/map/edit`)
    const map = page.locator('.editor-map canvas')
    await expect(map).toBeVisible({ timeout: 20_000 })

    await page.getByRole('button', { name: /^(Draw|Redraw) boundary$/ }).click()
    const box = (await map.boundingBox())!
    for (const [x, y] of [[0.3, 0.3], [0.7, 0.3], [0.7, 0.7], [0.3, 0.7]])
      await page.mouse.click(box.x + box.width * x, box.y + box.height * y)
    await page.getByRole('button', { name: 'Finish' }).first().click()
    await expect(page.getByText('Boundary saved.')).toBeVisible()

    const ao = await read('ao-config')
    expect((ao.boundary as { type: string } | null)?.type).toBe('Polygon')

    // A point, for everyone on the side.
    await page.mouse.click(box.x + box.width * 0.5, box.y + box.height * 0.5)
    await expect.poll(async () => ((await read('pois')).pois as unknown[]).length).toBe(poisBefore + 1)

    expect(cspErrors, 'the editor must run under Planning\'s CSP').toEqual([])
  })
})

/* M2 review M2: a half-drawn route is not lost when the leader leaves with Done while offline, or
 * reloads. The editor keeps the open draw on the device (lib/mapDraft.ts). Vitest covers each path
 * with a fake map; this one uses real MapLibre clicks and a real reload. */
test.describe('MP2 draft', () => {
  test.use({ viewport: { width: 1440, height: 900 } })

  test('a half-drawn route survives Done while offline, and a reload', async ({ page, context }) => {
    await signIn(page, BARON.email, BARON.password)
    await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()
    const planId = await page.evaluate(async () => {
      const token = window.localStorage.getItem('fc_token')
      const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
      const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
      return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? null
    })
    expect(planId, 'BARON leads Raven in the fixture').not.toBeNull()

    await page.goto(`/plan/plans/${planId}/map/edit`)
    const map = page.locator('.editor-map canvas')
    await expect(map).toBeVisible({ timeout: 20_000 })
    await page.getByRole('button', { name: 'Draw route' }).click()
    const box = (await map.boundingBox())!
    await page.mouse.click(box.x + box.width * 0.4, box.y + box.height * 0.4)
    await page.mouse.click(box.x + box.width * 0.6, box.y + box.height * 0.6)
    await expect(page.getByText('Click waypoints (2). Finish to save (needs 2+).')).toBeVisible()

    await context.setOffline(true)
    await page.getByRole('link', { name: 'Done' }).click()
    await expect(page).toHaveURL(new RegExp(`/plans/${planId}/map$`))
    await context.setOffline(false)

    await page.goto(`/plan/plans/${planId}/map/edit`)
    await page.reload()
    await expect(page.getByText('Your unfinished route is back. Finish it or cancel it.')).toBeVisible({ timeout: 20_000 })
    await expect(page.getByText('Click waypoints (2). Finish to save (needs 2+).')).toBeVisible()

    // Leave nothing behind: Cancel drops the draft from the device.
    await page.getByRole('button', { name: 'Cancel' }).first().click()
    expect(await page.evaluate((k) => localStorage.getItem(k), `blufor_draft:map:${planId}`)).toBeNull()
  })
})

/* P05 at 390 (#1037). BARON has a row on Raven's roster (Command, from the dev seed), so he has a
 * home to open. Nothing is given up here: the test stops at the question, so the fixture keeps
 * its place for every later run. */
test.describe('P05 at 390', () => {
  test.use({ viewport: { width: 390, height: 844 } })

  test('the player home shows the unit, the countdown and both actions', async ({ page }) => {
    await signIn(page, BARON.email, BARON.password)
    await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()
    const planId = await page.evaluate(async () => {
      const token = window.localStorage.getItem('fc_token')
      const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
      const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
      return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? null
    })
    expect(planId, 'BARON leads Raven in the fixture').not.toBeNull()

    await page.goto(`/plan/plans/${planId}/home`)
    await expect(page.getByTestId('unit-card')).toBeVisible()
    await expect(page.getByTestId('countdown')).toBeVisible()
    await expect(page.getByRole('link', { name: /Ask to change squad|change request is waiting/ })).toBeVisible()

    const giveUp = page.getByRole('button', { name: "I can't come: give up my place" })
    await expect(giveUp).toBeVisible()
    await giveUp.click()
    await expect(page.getByTestId('give-up')).toContainText('Playing for OPFOR instead?')
    await page.getByRole('button', { name: 'Keep my place' }).click()
    await expect(page.getByTestId('give-up')).toHaveCount(0)
  })
})

/* The narrow phones (#1080, review 2 minor 23). 360 and 320 are the widths a small Android phone has.
 * A page that scrolls sideways there hides part of itself, which is what "no clipping" rules out. The
 * page is measured two ways: the document must not scroll sideways, and no card, stat or row may
 * reach past the right edge of the window. The second check is the one that can fail on its own:
 * a child that sticks out of an `overflow-x-hidden` ancestor leaves the document width unchanged. */
for (const width of [360, 320]) {
  test.describe(`narrow phone, ${width} wide`, () => {
    test.use({ viewport: { width, height: 800 } })

    const clipped = (page: Page) =>
      page.evaluate(() => {
        const edge = window.innerWidth
        const out: string[] = []
        for (const el of Array.from(document.querySelectorAll('main *'))) {
          const r = (el as HTMLElement).getBoundingClientRect()
          if (r.width > 0 && r.right > edge + 1) out.push(`${el.tagName.toLowerCase()}.${String((el as HTMLElement).className).slice(0, 40)} right=${Math.round(r.right)}`)
        }
        return { sideways: document.documentElement.scrollWidth > edge + 1, out: out.slice(0, 5) }
      })

    test('P02a: the join page fits', async ({ page, request }) => {
      await signIn(page, BARON.email, BARON.password)
      const slug = await page.evaluate(async () => {
        const h = { Authorization: `Bearer ${window.localStorage.getItem('fc_token')}` }
        const plans = (await (await fetch('/plan/api/plans', { headers: h })).json()) as { lead: { id: string; sideName: string }[] }
        const id = plans.lead.find((x) => x.sideName.includes('Raven'))?.id
        const link = await fetch(`/plan/api/plans/${id}/recruiting/link`, { method: 'POST', headers: h })
        return link.ok ? ((await link.json()) as { slug: string | null }).slug : null
      })
      expect(slug, 'Raven has a join link').toBeTruthy()
      await page.evaluate(() => window.localStorage.clear())
      await page.route('**/api/join/*', async (route) => {
        const res = await route.fetch()
        const body = await res.json()
        body.sideName = 'TaskForceRavenNorthernExpeditionaryDetachment'
        await route.fulfill({ response: res, json: body })
      })
      await page.goto(`/plan/join/${slug}`)
      await expect(page.getByTestId('join-form-fields')).toBeVisible()
      await expect(page.getByText('TaskForceRavenNorthernExpeditionaryDetachment').first(), 'the stretched name is on the page').toBeVisible()
      const r = await clipped(page)
      expect(r.sideways, `the join page scrolls sideways at ${width}`).toBe(false)
      expect(r.out, `parts of the join page pass the right edge at ${width}`).toEqual([])
      void request
    })

    test('P05: the player home fits', async ({ page }) => {
      await signIn(page, BARON.email, BARON.password)
      const planId = await page.evaluate(async () => {
        const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${window.localStorage.getItem('fc_token')}` } })
        const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
        return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? null
      })
      expect(planId, 'BARON leads Raven in the fixture').not.toBeNull()
      /* The seed's names are short, so a page that clips long ones would pass on the seed alone. Stretch
       * the reader's own answer: a long squad name, a long callsign and a long net name. */
      await page.route('**/api/plans/*/my-home', async (route) => {
        const res = await route.fetch()
        const body = await res.json()
        body.squadName = 'Second Squad of the Third Platoon'
        body.squad = [{ callsign: 'WOLFHOUNDONESIX', name: 'Alexandria Montgomery-Featherstonehaugh', role: 'Rifleman', isMe: true, askedToMove: false }]
        body.nets = [{ name: 'Longhaulcommandnetworkname', unitName: 'Third Platoon headquarters', primary: 'FRS 8', alternate: 'FRS 12' }]
        await route.fulfill({ response: res, json: body })
      })
      await page.goto(`/plan/plans/${planId}/home`)
      await expect(page.getByTestId('unit-card')).toBeVisible()
      await expect(page.getByTestId('countdown')).toBeVisible()
      await expect(page.getByTestId('squad').getByText('WOLFHOUNDONESIX').first(), 'the stretched answer is on the page').toBeVisible()
      const r = await clipped(page)
      expect(r.sideways, `the player home scrolls sideways at ${width}`).toBe(false)
      expect(r.out, `parts of the player home pass the right edge at ${width}`).toEqual([])
    })

    test('the stat rows stack: the overview shows one card in a row', async ({ page }) => {
      await signIn(page, BARON.email, BARON.password)
      const planId = await page.evaluate(async () => {
        const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${window.localStorage.getItem('fc_token')}` } })
        const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
        return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? null
      })
      expect(planId, 'BARON leads Raven in the fixture').not.toBeNull()
      await page.goto(`/plan/plans/${planId}`)
      await expect(page.getByTestId('overview')).toBeVisible()
      const tops = await page.getByTestId('stat-signed-up').evaluate((el) => {
        const row = el.parentElement!
        return Array.from(row.children).map((c) => Math.round(c.getBoundingClientRect().top))
      })
      expect(tops.length, 'the overview has its four stat cards').toBe(4)
      // Stacked means every card starts lower than the one before. A two-up row repeats a top.
      expect(new Set(tops).size, `the stat cards stack at ${width}`).toBe(4)
      const r = await clipped(page)
      expect(r.sideways, `the overview scrolls sideways at ${width}: ${JSON.stringify(r.out)}`).toBe(false)
    })
  })
}

/* #1375. Three staff pages scrolled sideways on a 390 px phone: Radio was 535 px wide, Faction settings
 * 561 px and the Briefing editor 395 px. On Radio and Faction settings the "Edit" and "Actions" header
 * text is sr-only, which is position:absolute, and it escaped the table's scroller. The table itself may
 * scroll inside its card; the page must not. Measured at 390 and at 320, the narrowest phone we support. */
for (const width of [390, 320]) {
  test.describe(`staff pages fit a phone, ${width} wide`, () => {
    test.use({ viewport: { width, height: 844 }, hasTouch: true, isMobile: true })

    /** The document width against the window. `isMobile` matters: a phone zooms out to fit a page
     * wider than the screen, so innerWidth alone would hide the fault on a real device. */
    const widths = (page: Page) =>
      page.evaluate(() => ({ doc: document.documentElement.scrollWidth, win: window.innerWidth }))

    async function raven(page: Page): Promise<string> {
      await signIn(page, BARON.email, BARON.password)
      const id = await page.evaluate(async () => {
        const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${window.localStorage.getItem('fc_token')}` } })
        const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
        return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? null
      })
      expect(id, 'BARON leads Raven in the fixture').not.toBeNull()
      return id!
    }

    test('CM2: Radio does not scroll sideways', async ({ page }) => {
      const planId = await raven(page)
      await page.goto(`/plan/plans/${planId}/radio`)
      await expect(page.getByTestId('nets')).toBeVisible()
      // The case that broke: a leader sees the sr-only "Edit" header. Without it this test proves nothing.
      await expect(page.getByTestId('nets').locator('th .sr-only')).toHaveCount(1)
      const w = await widths(page)
      expect(w.win, 'the viewport is the phone width').toBe(width)
      expect(w.doc, `Radio is ${w.doc} px wide at ${width}`).toBeLessThanOrEqual(w.win)
    })

    test('S03: Faction settings does not scroll sideways', async ({ page }) => {
      const planId = await raven(page)
      await page.goto(`/plan/plans/${planId}/settings`)
      await expect(page.getByTestId('staff-rows')).toBeVisible()
      await expect(page.getByTestId('faction-settings').locator('th .sr-only').first()).toBeAttached()
      const w = await widths(page)
      expect(w.win, 'the viewport is the phone width').toBe(width)
      expect(w.doc, `Faction settings is ${w.doc} px wide at ${width}`).toBeLessThanOrEqual(w.win)
    })

    test('B01: the Briefing editor does not scroll sideways', async ({ page }) => {
      const planId = await raven(page)
      const api = (method: string, path: string, body?: unknown) =>
        page.evaluate(async ({ method, url, body }) => {
          const res = await fetch(url, {
            method,
            headers: { Authorization: `Bearer ${window.localStorage.getItem('fc_token')}`, 'Content-Type': 'application/json' },
            body: body === undefined ? undefined : JSON.stringify(body),
          })
          return { status: res.status, json: res.status === 204 ? null : ((await res.json().catch(() => null)) as { id?: string } | null) }
        }, { method, url: `/plan/api/plans/${planId}/info-sections${path}`, body })

      // The editor shows only with a section open. A unique one, removed after, so a rerun starts clean.
      const made = await api('POST', '', { title: `E2E width ${Date.now()}`, bodyMarkdown: 'Hold **OBJ HAMMER**.', audience: 'everyone' })
      expect(made.status).toBe(201)
      try {
        await page.goto(`/plan/plans/${planId}/briefing`)
        await expect(page.getByTestId('briefing-editor')).toBeVisible()
        await expect(page.getByRole('toolbar', { name: 'Formatting' })).toBeVisible()
        const w = await widths(page)
        expect(w.win, 'the viewport is the phone width').toBe(width)
        expect(w.doc, `the Briefing editor is ${w.doc} px wide at ${width}`).toBeLessThanOrEqual(w.win)
      } finally {
        expect((await api('DELETE', `/${made.json!.id}`)).status).toBeLessThan(300)
      }
    })
  })
}

/*
 * H01, the Units builder (#1020): a native drag moves a player between squads. The page uses HTML5
 * drag-and-drop; Playwright's dragTo does not drive HTML5 DnD reliably, so this dispatches the drag
 * events with one shared DataTransfer, the documented way. It restores the move at the end, so the H01
 * screenshot and the roster counts the other tests read are unchanged.
 */
test('H01: a native drag moves a player into another squad', async ({ page }) => {
  await signIn(page, BARON.email, BARON.password)
  await page.goto('/plan/plans')
  await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()

  const pick = await page.evaluate(async () => {
    const token = window.localStorage.getItem('fc_token')
    const h = { Authorization: `Bearer ${token}` }
    const plans = (await (await fetch('/plan/api/plans', { headers: h })).json()) as {
      lead: { id: string; sideName?: string; eventName?: string }[]
    }
    const planId =
      plans.lead.find((x) => x.eventName?.includes('KESTREL RIDGE'))?.id ??
      plans.lead.find((x) => x.sideName?.includes('Raven'))?.id ??
      plans.lead[0]?.id
    if (!planId) return null
    const tree = (await (await fetch(`/plan/api/plans/${planId}/units`, { headers: h })).json()) as {
      platoons: { squads: { id: string; players: { id: string }[] }[] }[]
    }
    const squads = tree.platoons.flatMap((p) => p.squads)
    const from = squads.find((s) => s.players.length > 0)
    const to = squads.find((s) => from && s.id !== from.id && s.players.length < 10)
    return from && to ? { planId, playerId: from.players[0].id, fromId: from.id, toId: to.id } : null
  })
  if (!pick) throw new Error('the Raven seed has no two squads to drag a player between')

  await page.goto(`/plan/plans/${pick.planId}/units`)
  await expect(page.getByTestId('units-page')).toBeVisible()
  const player = page.getByTestId(`player-${pick.playerId}`)
  const target = page.getByTestId(`squad-${pick.toId}`)
  await expect(player).toBeVisible()

  const dataTransfer = await page.evaluateHandle(() => new DataTransfer())
  await player.dispatchEvent('dragstart', { dataTransfer })
  await target.dispatchEvent('dragover', { dataTransfer })
  await target.dispatchEvent('drop', { dataTransfer })
  await player.dispatchEvent('dragend', { dataTransfer })

  // After the drop the page reloads from the API, so the player row now sits inside the target squad.
  await expect(page.getByTestId(`squad-${pick.toId}`).getByTestId(`player-${pick.playerId}`)).toBeVisible()

  await page.evaluate(async ({ planId, playerId, fromId }) => {
    const token = window.localStorage.getItem('fc_token')
    await fetch(`/plan/api/plans/${planId}/players/${playerId}/squad`, {
      method: 'PUT',
      headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
      body: JSON.stringify({ squadId: fromId }),
    })
  }, pick)
})

/*
 * H01 with 10 platoons (#1081, Review 2 Minor 24). A 300-player side has about 10 platoons, and the
 * board's "Scroll right: 3 more platoons" hid most of them. The test adds platoons to Raven up to 10,
 * then checks at 1440 and 390 wide: the page does not scroll sideways, the picker lists all 10, and a
 * pick shows that one platoon. It deletes the platoons it added, so the other tests see the seed.
 */
test('H01: 10 platoons are usable without a sideways scroll, at 1440 and 390', async ({ page }) => {
  await signIn(page, BARON.email, BARON.password)
  await page.goto('/plan/plans')
  await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()

  const setup = await page.evaluate(async () => {
    const token = window.localStorage.getItem('fc_token')
    const h = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }
    const plans = (await (await fetch('/plan/api/plans', { headers: h })).json()) as {
      lead: { id: string; sideName?: string; eventName?: string }[]
    }
    const planId =
      plans.lead.find((x) => x.eventName?.includes('KESTREL RIDGE'))?.id ??
      plans.lead.find((x) => x.sideName?.includes('Raven'))?.id ??
      plans.lead[0]?.id
    if (!planId) return null
    const tree = (await (await fetch(`/plan/api/plans/${planId}/units`, { headers: h })).json()) as {
      platoons: { id: string; isCommandElement: boolean }[]
    }
    const have = tree.platoons.filter((p) => !p.isCommandElement).length
    const added: string[] = []
    for (let i = have + 1; i <= 10; i++) {
      const res = await fetch(`/plan/api/plans/${planId}/platoons`, {
        method: 'POST', headers: h, body: JSON.stringify({ name: `Platoon ${i}` }),
      })
      if (res.status !== 201) return { planId, added, error: `add platoon ${i}: ${res.status}` }
      const { id } = (await res.json()) as { id: string }
      added.push(id)
      const sq = await fetch(`/plan/api/plans/${planId}/platoons/${id}/squads`, {
        method: 'POST', headers: h, body: JSON.stringify({ name: `${i}-1` }),
      })
      if (sq.status !== 201) return { planId, added, error: `add squad ${i}-1: ${sq.status}` }
    }
    return { planId, added, error: null }
  })
  if (!setup) throw new Error('BARON leads no side, so there are no units to check')

  const sideways = () => page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1)
  const cards = page.locator('section[data-testid^="platoon-"]')
  try {
    expect(setup.error, 'the test could not add the platoons').toBeNull()
    expect(setup.added.length, 'Raven already had 10 platoons, so the test added none to pick').toBeGreaterThan(0)

    for (const width of [1440, 390]) {
      await page.setViewportSize({ width, height: width === 390 ? 844 : 900 })
      await page.goto(`/plan/plans/${setup.planId}/units`)
      await expect(page.getByTestId('units-page')).toBeVisible()
      await expect(page.getByTestId('platoon-picker')).toBeVisible()
      // "All platoons" first: every one of the 10 is on the page, stacked, none off to the side.
      await expect(cards).toHaveCount(10)
      expect(await sideways(), `the units page scrolls sideways at ${width} with 10 platoons`).toBe(false)

      const last = setup.added[setup.added.length - 1]
      if (width === 1440) {
        await expect(page.locator('[data-testid^="platoon-pick-"]:not([data-testid="platoon-pick-select"])')).toHaveCount(11)
        await page.getByTestId(`platoon-pick-${last}`).click()
      } else {
        await expect(page.getByTestId('platoon-pick-select').locator('option')).toHaveCount(11)
        await page.getByTestId('platoon-pick-select').selectOption(last)
      }
      await expect(cards).toHaveCount(1)
      await expect(page.getByTestId(`platoon-${last}`)).toBeVisible()
      expect(await sideways(), `the units page scrolls sideways at ${width} with one platoon picked`).toBe(false)
    }
  } finally {
    await page.evaluate(async ({ planId, added }) => {
      const token = window.localStorage.getItem('fc_token')
      for (const id of added) {
        await fetch(`/plan/api/plans/${planId}/platoons/${id}`, { method: 'DELETE', headers: { Authorization: `Bearer ${token}` } })
      }
    }, setup)
  }
})

/*
 * H02 and H03 at 390 wide (#1021). A phone cannot drag, so a tap opens the move sheet and the sheet must
 * reach every squad. A unit leader gets the view-only page and no edit control. Both pages must also fit
 * the screen: a page that scrolls sideways hides squads, which is what "every squad reachable" rules out.
 */
test.describe('Units at 390 wide', () => {
  test.use({ viewport: { width: 390, height: 844 }, hasTouch: true })

  const overflowsSideways = (page: Page) =>
    page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1)

  test('H02: a tap opens the move sheet, and the sheet moves a player into any squad', async ({ page }) => {
    await signIn(page, BARON.email, BARON.password)
    await page.goto('/plan/plans')
    await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()

    const pick = await page.evaluate(async () => {
      const token = window.localStorage.getItem('fc_token')
      const h = { Authorization: `Bearer ${token}` }
      const plans = (await (await fetch('/plan/api/plans', { headers: h })).json()) as {
        lead: { id: string; sideName?: string; eventName?: string }[]
      }
      const planId =
        plans.lead.find((x) => x.eventName?.includes('KESTREL RIDGE'))?.id ??
        plans.lead.find((x) => x.sideName?.includes('Raven'))?.id ??
        plans.lead[0]?.id
      if (!planId) return null
      const tree = (await (await fetch(`/plan/api/plans/${planId}/units`, { headers: h })).json()) as {
        platoons: { id: string; squads: { id: string; name: string; players: { id: string }[] }[] }[]
      }
      const squads = tree.platoons.flatMap((p) => p.squads.map((s) => ({ ...s, platoonId: p.id })))
      const from = squads.find((s) => s.players.length > 0)
      const to = squads.find((s) => from && s.id !== from.id && s.players.length < 10)
      return from && to
        ? { planId, playerId: from.players[0].id, fromId: from.id, toId: to.id, toName: to.name, toPlatoonId: to.platoonId }
        : null
    })
    if (!pick) throw new Error('the Raven seed has no two squads to move a player between')

    await page.goto(`/plan/plans/${pick.planId}/units`)
    await expect(page.getByTestId('units-page')).toBeVisible()
    expect(await overflowsSideways(page), 'the page scrolls sideways at 390').toBe(false)

    // A plain tap on the row opens the sheet, and the desktop menu stays hidden.
    await page.getByTestId(`player-${pick.playerId}`).click()
    const sheet = page.getByTestId('move-sheet')
    await expect(sheet).toBeVisible()
    await expect(page.getByTestId('move-menu')).toBeHidden()

    // Switch to the platoon that holds the target squad, pick it, and confirm.
    await sheet.getByTestId('sheet-platoon').selectOption(pick.toPlatoonId)
    await sheet.getByRole('radio', { name: new RegExp(pick.toName) }).check()
    await sheet.getByTestId('sheet-confirm').click()

    await expect(page.getByTestId(`squad-${pick.toId}`).getByTestId(`player-${pick.playerId}`)).toBeVisible()

    await page.evaluate(async ({ planId, playerId, fromId }) => {
      const token = window.localStorage.getItem('fc_token')
      await fetch(`/plan/api/plans/${planId}/players/${playerId}/squad`, {
        method: 'PUT',
        headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
        body: JSON.stringify({ squadId: fromId }),
      })
    }, pick)
  })

  test('H03: a squad leader sees the units, view only, with no way to edit', async ({ page }) => {
    await signIn(page, VIPER.email, VIPER.password)
    await page.goto('/plan/plans')
    await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()
    const planId = await page.evaluate(async () => {
      const token = window.localStorage.getItem('fc_token')
      const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
      const body = (await res.json()) as { lead: { id: string; sideName: string }[]; playIn: { id: string; sideName: string }[] }
      const all = [...(body.lead ?? []), ...(body.playIn ?? [])]
      return all.find((x) => x.sideName.includes('Raven'))?.id ?? all[0]?.id ?? null
    })
    if (!planId) throw new Error('VIPER is on no side, so there is no H03 to check')

    await page.goto(`/plan/plans/${planId}/units`)
    await expect(page.getByTestId('units-view-only')).toBeVisible()
    await expect(page.getByTestId('view-only-note')).toContainText('View only.')
    expect(await overflowsSideways(page), 'the page scrolls sideways at 390').toBe(false)

    // The builder's controls are absent, not just hidden.
    await expect(page.getByTestId('units-page')).toHaveCount(0)
    await expect(page.getByTestId('add-platoon')).toHaveCount(0)
    expect(await page.locator('[draggable]').count()).toBe(0)
    await expect(page.getByRole('button', { name: /move|rename|delete/i })).toHaveCount(0)
  })
})

/* B01, the briefing editor (#1023), against the real stack. It writes a section, previews it, publishes
 * it, and reads it back through the API, so the editor, the lock, the strip of raw HTML and the tables are
 * all in the path. The section has a unique title and the test deletes it, so a second run on the same
 * database starts where the first did. */
test.describe('B01 briefing', () => {
  test.use({ viewport: { width: 1440, height: 900 } })

  test('writes a section, previews it, publishes it, and removes it', async ({ page }) => {
    const cspErrors: string[] = []
    page.on('console', (m) => { if (/Content Security Policy|Refused to/i.test(m.text())) cspErrors.push(m.text()) })

    await signIn(page, BARON.email, BARON.password)
    await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()
    const planId = await page.evaluate(async () => {
      const token = window.localStorage.getItem('fc_token')
      const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
      const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
      return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? null
    })
    expect(planId, 'BARON leads Raven in the fixture').not.toBeNull()
    const sections = () =>
      page.evaluate(async (url) => {
        const token = window.localStorage.getItem('fc_token')
        return (await (await fetch(url, { headers: { Authorization: `Bearer ${token}` } })).json()) as {
          title: string; bodyMarkdown: string; publishedAt: string | null; lock: { mine: boolean } | null
        }[]
      }, `/plan/api/plans/${planId}/info-sections`)

    await page.goto(`/plan/plans/${planId}/briefing`)
    await expect(page.getByRole('heading', { name: 'Briefing', level: 1 })).toBeVisible()

    const title = `E2E ${Date.now()}`
    // The empty state offers the outline; otherwise the list has "+ Add". Both end with a new section open.
    const empty = page.getByRole('button', { name: 'Add one section' })
    if (await empty.isVisible().catch(() => false)) await empty.click()
    else await page.getByRole('button', { name: 'Add', exact: true }).click()

    await expect(page.getByLabel('Section title')).toHaveValue('New section')
    await page.getByLabel('Section title').fill(title)
    await page.getByLabel('Section text').fill('## Scoring\n- **HAMMER**: 10 points\n<script>window.pwned = true</script>')

    // The preview shows Markdown, and shows the HTML as text.
    await page.getByRole('button', { name: 'Preview' }).click()
    await expect(page.getByLabel('Preview').locator('li strong')).toHaveText('HAMMER')
    await expect(page.getByLabel('Preview')).toContainText('<script>window.pwned = true</script>')
    expect(await page.evaluate(() => (window as unknown as { pwned?: boolean }).pwned)).toBeUndefined()

    // A draft is saved but not published: the API says so.
    await page.getByRole('button', { name: 'Save draft' }).click()
    // A section that was never published shows "Draft". "Saved, not published" is for an edit to a published one.
    await expect(page.getByText('Unsaved changes')).toHaveCount(0)
    await expect(page.getByText('Not published yet')).toBeVisible()
    let mine = (await sections()).find((x) => x.title === title)
    expect(mine?.publishedAt, 'a saved draft is not published').toBeNull()
    expect(mine?.lock?.mine, 'the editor holds the section lock').toBe(true)

    await page.getByRole('button', { name: 'Publish changes' }).click()
    await expect(page.getByText('Published', { exact: true }).first()).toBeVisible()
    mine = (await sections()).find((x) => x.title === title)
    expect(mine?.publishedAt).not.toBeNull()
    // The server stripped the raw HTML when it saved the text.
    expect(mine?.bodyMarkdown).not.toContain('<script')

    await page.getByRole('button', { name: 'Delete this section' }).click()
    await page.getByRole('button', { name: 'Delete it' }).click()
    await expect.poll(async () => (await sections()).some((x) => x.title === title)).toBe(false)
    expect(cspErrors, 'the editor must run under Planning\'s CSP').toEqual([])
  })
})

/* B04, the A4 print briefing (#1025), against the real stack. It prints the real page to a PDF with the
 * browser's own print path, the same one a leader uses, and reads the PDF back: the page size, the text,
 * and that the app chrome did not print. A section with a unique title is published first and removed
 * after, so a second run on the same database starts where the first did. */
test.describe('B04 print briefing', () => {
  test.use({ viewport: { width: 1440, height: 900 } })

  test('prints an A4 PDF with the published text and no app chrome', async ({ page }) => {
    await signIn(page, BARON.email, BARON.password)
    await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()
    const planId = await page.evaluate(async () => {
      const token = window.localStorage.getItem('fc_token')
      const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
      const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
      return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? null
    })
    expect(planId, 'BARON leads Raven in the fixture').not.toBeNull()
    const api = (method: string, path: string, body?: unknown) =>
      page.evaluate(async ({ method, url, body }) => {
        const token = window.localStorage.getItem('fc_token')
        const res = await fetch(url, { method, headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }, body: body === undefined ? undefined : JSON.stringify(body) })
        return { status: res.status, json: res.status === 204 ? null : ((await res.json().catch(() => null)) as { id?: string } | null) }
      }, { method, url: `/plan/api/plans/${planId}/info-sections${path}`, body })

    const title = `E2E print ${Date.now()}`
    const draftTitle = `E2E draft ${Date.now()}`
    const made = await api('POST', '', { title, bodyMarkdown: 'Hold **OBJ HAMMER** until ENDEX.', audience: 'everyone' })
    const draft = await api('POST', '', { title: draftTitle, bodyMarkdown: 'Not ready.', audience: 'everyone' })
    expect(made.status).toBe(201)
    expect(draft.status).toBe(201)
    try {
      expect((await api('POST', `/${made.json!.id}/publish`)).status).toBeLessThan(300)

      await page.goto(`/plan/plans/${planId}/briefing/print`)
      await expect(page.getByTestId('brief-sheet')).toBeVisible()
      await page.emulateMedia({ media: 'print' })
      // The chrome around the sheet is gone in print: the sidebar and the header.
      expect(await page.locator('aside').first().evaluate((el) => getComputedStyle(el).display)).toBe('none')
      expect(await page.locator('header').first().evaluate((el) => getComputedStyle(el).display)).toBe('none')

      const pdf = await page.pdf({ preferCSSPageSize: true })
      expect(pdf.length, 'the PDF has content').toBeGreaterThan(2000)
      const text = pdf.toString('latin1')
      // A4 is 595 x 842 points. Letter would be 612 x 792, so this fails if @page brief stops applying.
      const box = text.match(/\/MediaBox\s*\[\s*0\s+0\s+([\d.]+)\s+([\d.]+)\s*\]/)
      expect(box, 'the PDF names a page size').not.toBeNull()
      expect(Number(box![1])).toBeCloseTo(595.28, 0)
      expect(Number(box![2])).toBeCloseTo(841.89, 0)

      // The text: read with pdftotext when the host has it. The A4 size above is checked either way.
      let words: string | null = null
      try {
        words = execFileSync('pdftotext', ['-layout', '-', '-'], { input: pdf }).toString('utf8')
      } catch {
        test.info().annotations.push({ type: 'note', description: 'pdftotext not installed: PDF text not read' })
      }
      if (words !== null) {
        expect(words).toContain(title)
        expect(words).toContain('OBJ HAMMER')
        expect(words, 'a draft is not printed').not.toContain(draftTitle)
        expect(words, 'the app header does not print').not.toContain('My plans')
        expect(words).toMatch(/page 1 of \d+/)
      }
    } finally {
      await page.emulateMedia({ media: 'screen' })
      await api('DELETE', `/${made.json!.id}`)
      await api('DELETE', `/${draft.json!.id}`)
    }
  })
})

/* G02b, G06 and B02 (#1054, #1064 to #1066, #1024). The dev-only /api/dev/game-day route (state=hold, state=changes)
 * puts Raven in a held scheduled send, or in a finished send with changes since. It is removed again in `finally`. */
test.describe('After the send, on the real stack', () => {
  test.use({ viewport: { width: 1440, height: 900 } })

  async function ravenAs(page: Page, who: { email: string; password: string }): Promise<string> {
    await signIn(page, who.email, who.password)
    await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()
    const id = await page.evaluate(async () => {
      const token = window.localStorage.getItem('fc_token')
      const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
      const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
      return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? null
    })
    expect(id, 'the account leads Raven in the fixture').not.toBeNull()
    return id!
  }
  const dev = (page: Page, state: string | null) =>
    page.evaluate(async (st) => (await fetch(st ? `/plan/api/dev/game-day?state=${st}` : '/plan/api/dev/game-day', { method: st ? 'POST' : 'DELETE' })).status, state)

  test('G02b: a send on hold shows why, and offers the three actions', async ({ page }) => {
    const planId = await ravenAs(page, BARON)
    try {
      expect(await dev(page, 'hold')).toBe(200)
      await page.goto(`/plan/plans/${planId}/send`)
      await expect(page.getByTestId('send-card')).toHaveAttribute('data-state', 'hold')
      await expect(page.getByTestId('hold-banner')).toContainText('On hold')
      await expect(page.getByTestId('hold-detail')).toContainText('A required check failed')
      await expect(page.getByRole('button', { name: 'Change time' })).toBeVisible()
      await expect(page.getByTestId('send-now')).toBeVisible()
      await expect(page.getByRole('button', { name: 'Cancel sending' })).toBeVisible()
      await expect(page.locator('body')).not.toContainText(/ATLAS and BARON/)
    } finally {
      await dev(page, null)
    }
  })

  test('G06: the changes list shows what changed, greys the rename, and counts the ticks', async ({ page }) => {
    const planId = await ravenAs(page, BARON)
    try {
      expect(await dev(page, 'changes')).toBe(200)
      await page.goto(`/plan/plans/${planId}/tracking`)
      await page.getByTestId('review-and-send').click()
      await expect(page.getByTestId('change-list')).toBeVisible()
      const rows = page.getByTestId('change')
      expect(await rows.count(), 'the seed makes at least five changes').toBeGreaterThanOrEqual(5)
      await expect(page.getByTestId('change-list')).toContainText('Unit renamed')
      await expect(page.getByTestId('change-list')).toContainText('removed')
      // The count on the button is the number of ticks. Untick one and it goes down by one.
      const boxes = page.getByTestId('change-list').getByRole('checkbox')
      const checked = await boxes.evaluateAll((els) => els.filter((e) => (e as HTMLInputElement).checked).length)
      const button = page.getByTestId('send-changes-button')
      await expect(button).toContainText(`Send ${checked} change`)
      await boxes.first().uncheck()
      await expect(button).toContainText(`Send ${checked - 1} change`)
    } finally {
      await dev(page, null)
    }
  })

  test('B02: the reader page opens for staff and shows the briefing sub line', async ({ page }) => {
    const planId = await ravenAs(page, BARON)
    await page.goto(`/plan/plans/${planId}/briefing/read`)
    await expect(page.getByTestId('briefing-reader')).toBeVisible()
    await expect(page.getByTestId('briefing-sub')).toContainText('Task Force Raven')
  })
})

/* #1084, review 2 Minor 25: touch targets and the offline banner over a scrim.
 *
 * Two checks per width. The bounding box is the plain one: the C04/E04 copy icon and the G05 and
 * faction "⋯" menus are at least 24 px (WCAG 2.2 2.5.8) at 1440 and at least 44 px at 390. axe then
 * runs its own target-size and colour-contrast rules over the same page, so a control the box
 * check does not name is still caught. */
for (const vp of [
  { w: 1440, h: 900, min: 24 },
  { w: 390, h: 844, min: 44 },
]) {
  test.describe(`touch targets at ${vp.w} wide, #1084`, () => {
    test.use({ viewport: { width: vp.w, height: vp.h } })

    async function planOf(page: Page): Promise<string> {
      await signIn(page, BARON.email, BARON.password)
      await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()
      const id = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
        const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
        return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? null
      })
      expect(id, 'the account leads Raven in the fixture').not.toBeNull()
      return id!
    }

    async function expectBox(page: Page, label: string | RegExp) {
      const box = await page.getByRole('button', { name: label }).first().boundingBox()
      expect(box, `${label} is on the page`).not.toBeNull()
      expect(box!.width, `${label} width`).toBeGreaterThanOrEqual(vp.min)
      expect(box!.height, `${label} height`).toBeGreaterThanOrEqual(vp.min)
    }

    async function axeTargets(page: Page) {
      const r = await new AxeBuilder({ page }).withRules(['target-size', 'color-contrast']).analyze()
      expect(
        r.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(' | ')}`),
        'axe target-size and color-contrast',
      ).toEqual([])
    }

    test('E04: the copy icon is a real target', async ({ page }) => {
      const planId = await planOf(page)
      await page.goto(`/plan/plans/${planId}/recruiting`)
      // The fixture's Raven may have no link yet; the control under test is on the live link card.
      const make = page.getByRole('button', { name: /make the link/i })
      const link = page.getByTestId('join-link')
      await expect(make.or(link)).toBeVisible()
      if (await make.isVisible()) await make.click()
      await expect(link).toBeVisible()
      await expectBox(page, 'Copy the join link')
      await axeTargets(page)
    })

    /* The G05 row menu sits in a roster table that only has rows when real Tracking reports players;
     * the dev seed and the fake Tracking give squads, not rows, so its size is held by the vitest
     * guard (TouchTargets.test.ts) and GameDayPage.test.tsx. The faction "⋯" menu is the same
     * control on a page this stack can reach. */
    test('S03: the co-leader row menu is a real target', async ({ page }) => {
      const planId = await planOf(page)
      await page.goto(`/plan/plans/${planId}/settings`)
      await expect(page.getByRole('button', { name: /^Actions for / }).first()).toBeVisible()
      await expectBox(page, /^Actions for /)
      await axeTargets(page)
    })

    test('X01: the offline banner stays readable over a dialog scrim', async ({ page, context }) => {
      const planId = await planOf(page)
      await page.goto(`/plan/plans/${planId}/settings`)
      await context.setOffline(true)
      const banner = page.getByRole('status').filter({ hasText: 'You are offline' })
      await expect(banner).toBeVisible()
      // The banner is the topmost thing at its own centre: no scrim is painted over it.
      const onTop = await banner.evaluate((el) => {
        const r = el.getBoundingClientRect()
        const hit = document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2)
        return !!hit && el.contains(hit)
      })
      expect(onTop, 'nothing is painted over the banner').toBe(true)
      const r = await new AxeBuilder({ page }).include('[role="status"]').withRules(['color-contrast']).analyze()
      expect(r.violations.map((v) => v.id), 'banner text is at least 4.5:1').toEqual([])
      await context.setOffline(false)
    })
  })
}

/* K00, the field page (#1087): a field owner adds the field, its rules and waiver link, adds staff,
 * and hands the field over. A fresh account owns it, so BARON's plans are not touched. */
test('K00: add a field, set its rules, add staff and hand the field over', async ({ page }) => {
  const email = `field.owner.${Date.now() % 1000000}@example.com`
  await signIn(page, email, 'field-owner-password')
  await expect(page.getByRole('heading', { name: 'Account made' })).toBeVisible()
  await page.getByLabel('Name').fill('Dee Marsh')
  await page.getByRole('button', { name: 'Continue' }).click()
  await expect(page).not.toHaveURL(/welcome/)

  // A new owner has no field, so the account menu has no "Your fields". The first field starts where plans start.
  await page.getByRole('button', { name: 'Account menu' }).click()
  await expect(page.getByRole('menuitem', { name: 'Your fields' })).toHaveCount(0)
  await page.keyboard.press('Escape')
  await page.goto('/plan/plans/new')
  await page.getByRole('link', { name: 'Start with your field' }).click()
  await page.getByLabel('Field name').fill('Cedar Hill Airsoft')
  await page.getByLabel('Where it is').fill('Bastrop, TX')
  await page.getByRole('button', { name: 'Add the field' }).click()

  const fieldPage = page.getByTestId('field-page')
  await expect(fieldPage.getByRole('heading', { name: 'Cedar Hill Airsoft' })).toBeVisible()
  await expect(fieldPage).toContainText('Bastrop, TX · your field')

  // Rules and the waiver link. The page says plainly that BLUFOR records nothing.
  const rules = page.getByTestId('field-rules')
  await rules.getByRole('button', { name: 'Edit' }).click()
  await page.getByLabel('FPS limits').fill('AEG 400 · DMR 450, 30 m')
  await page.getByLabel('Eye protection').fill('Full seal, ANSI Z87.1+')
  await page.getByLabel('Waiver').fill('cedarhill.example/waiver')
  await rules.getByRole('button', { name: 'Save' }).click()
  await expect(rules).toContainText('cedarhill.example/waiver (a link; signed at the gate)')

  // Staff, then the hand-over.
  const staff = page.getByTestId('field-staff')
  await staff.getByRole('button', { name: 'Add' }).click()
  await page.getByLabel('Their email').fill(BARON.email)
  await staff.getByRole('button', { name: 'Add to staff' }).click()
  await expect(staff).toContainText('Staff · can run events')

  await staff.getByRole('button', { name: 'Transfer ownership' }).click()
  await page.getByLabel('New owner').selectOption({ label: BARON.displayName })
  await staff.getByRole('button', { name: 'Hand over the field' }).click()
  await expect(fieldPage).toContainText('Bastrop, TX · you are on the staff')
  await expect(staff.getByRole('button', { name: 'Transfer ownership' })).toHaveCount(0)
  await expect(staff.getByRole('button', { name: 'Add' })).toHaveCount(0)

  // No internal labels on the page: no board ids, no issue numbers, no enum names.
  const text = await fieldPage.innerText()
  expect(text).not.toMatch(/\bK0\d\b|#\d{3,}|signUpOpen|inTracking|FieldRole/)

  // "New event at this field" opens K01 for this field.
  await page.getByRole('link', { name: 'New event at this field' }).click()
  await expect(page.getByRole('heading', { name: 'New event at Cedar Hill Airsoft' })).toBeVisible()
})

/* K01, copy last year's event (#1088). Year one starts from the template; year two is a copy. The
 * acceptance is "year two takes minutes": this times year two, from the field page to the new plan,
 * with a ceiling far below a minute so a slow page or an extra step shows up as a failure. */
test('K01: year two from a copy of last year, timed', async ({ page }) => {
  const email = `field.k01.${Date.now() % 1000000}@example.com`
  await signIn(page, email, 'field-owner-password')
  await expect(page.getByRole('heading', { name: 'Account made' })).toBeVisible()
  await page.getByLabel('Name').fill('Dee Marsh')
  await page.getByRole('button', { name: 'Continue' }).click()
  await expect(page).not.toHaveURL(/welcome/)
  // A new owner has no field, so the account menu has no "Your fields". The first field starts where plans start.
  await page.getByRole('button', { name: 'Account menu' }).click()
  await expect(page.getByRole('menuitem', { name: 'Your fields' })).toHaveCount(0)
  await page.keyboard.press('Escape')
  await page.goto('/plan/plans/new')
  await page.getByRole('link', { name: 'Start with your field' }).click()
  await page.getByLabel('Field name').fill('Cedar Hill Airsoft')
  await page.getByLabel('Where it is').fill('Bastrop, TX')
  await page.getByRole('button', { name: 'Add the field' }).click()
  const fieldPage = page.getByTestId('field-page')
  await expect(fieldPage.getByRole('heading', { name: 'Cedar Hill Airsoft' })).toBeVisible()
  const fieldUrl = page.url()

  // Year one: there is nothing to copy, so the template is chosen.
  await page.getByRole('link', { name: 'New event at this field' }).click()
  await expect(page.getByTestId('start-template').getByRole('radio')).toBeChecked()
  await expect(page.getByTestId('start-copy')).toContainText('No past event here yet')
  await page.getByLabel('New date').fill('2026-01-17')
  await page.getByRole('button', { name: 'Create Cedar Hill Airsoft 2026' }).click()
  await expect(page).toHaveURL(/\/events\/[0-9a-f-]{36}/)

  // Year two, timed from the field page to the new plan.
  await page.goto(fieldUrl)
  const started = Date.now()
  await page.getByRole('link', { name: 'New event at this field' }).click()
  const copy = page.getByTestId('start-copy')
  await expect(copy.getByRole('radio')).toBeChecked()
  await expect(page.getByLabel("Last year's event", { exact: true })).toContainText('Cedar Hill Airsoft 2026 · Sat Jan 17, 2026 · 0 players')
  await expect(page.getByLabel('New date')).toHaveValue('2027-01-16')
  await expect(page.getByTestId('kept')).toContainText('BLUFOR and OPFOR')
  await expect(copy).toContainText('Nothing is emailed until you publish.')
  const text = await page.getByTestId('field-event-new').innerText()
  expect(text).not.toMatch(/\bK0\d\b|#\d{3,}|playWith|emergencyContact|FieldEvent/)
  await page.getByRole('button', { name: 'Create Cedar Hill Airsoft 2027' }).click()
  // The new event opens on its event page, K02 (#1089).
  await expect(page).toHaveURL(/\/events\/[0-9a-f-]{36}/)
  await expect(page.getByRole('heading', { name: 'Cedar Hill Airsoft 2027' })).toBeVisible()
  const seconds = (Date.now() - started) / 1000
  console.log(`K01 year two took ${seconds.toFixed(1)} s`)
  expect(seconds).toBeLessThan(30)

  // The field page lists both years, one line each.
  await page.goto(fieldUrl)
  const events = page.getByTestId('field-events')
  await expect(events).toContainText('Cedar Hill Airsoft 2027')
  await expect(events).toContainText('Cedar Hill Airsoft 2026')
})

/* K02, the event page (#1089). Ten players sign up on BLUFOR, four of them as two pairs of friends
 * ("play with"). Auto-balance makes 5 and 5 and keeps each pair in one squad. A walk-up then lands on
 * the smaller side. The page text has no board ids, issue numbers or field names. */
test('K02: auto-balance keeps friends together and a walk-up lands on the smaller side', async ({ page }) => {
  const email = `field.k02.${Date.now() % 1000000}@example.com`
  await signIn(page, email, 'field-owner-password')
  await expect(page.getByRole('heading', { name: 'Account made' })).toBeVisible()
  await page.getByLabel('Name').fill('Dee Marsh')
  await page.getByRole('button', { name: 'Continue' }).click()
  await expect(page).not.toHaveURL(/welcome/)
  const made = await page.evaluate(async () => {
    const token = window.localStorage.getItem('fc_token')
    const h = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }
    const field = (await (await fetch('/plan/api/fields', { method: 'POST', headers: h, body: JSON.stringify({ name: 'Cedar Hill Airsoft', location: 'Bastrop, TX' }) })).json()) as { id: string }
    const ev = (await (await fetch(`/plan/api/fields/${field.id}/events`, {
      method: 'POST', headers: h,
      body: JSON.stringify({ name: 'Winter Op 2027', startsOn: '2027-01-16', startsAtTime: '10:00', endsAtTime: '15:00', timeZone: 'America/Chicago' }),
    })).json()) as { id: string; planIds: string[] }
    const stamp = Date.now() % 100000
    const rows = ['name,email,callsign,play with',
      ...Array.from({ length: 10 }, (_, n) => `Player ${n},k02p${n}.${stamp}@example.com,P${n}${stamp},${n === 0 ? `P1${stamp}` : n === 2 ? `Player 3` : ''}`)]
    const form = new FormData()
    form.append('file', new Blob([rows.join('\n')], { type: 'text/csv' }), 'signups.csv')
    const res = await fetch(`/plan/api/plans/${ev.planIds[0]}/roster/commit`, { method: 'POST', headers: { Authorization: `Bearer ${token}` }, body: form })
    if (!res.ok) throw new Error(`roster: ${res.status} ${await res.text()}`)
    return { fieldId: field.id, eventId: ev.id, stamp }
  })
  await page.goto(`/plan/fields/${made.fieldId}/events/${made.eventId}`)
  const sides = page.getByTestId('event-sides')
  await expect(sides.getByRole('region', { name: 'BLUFOR' })).toContainText('BLUFOR · 10 players')
  await expect(sides.getByRole('region', { name: 'OPFOR' })).toContainText('OPFOR · 0 players')
  await page.getByRole('button', { name: 'Auto-balance' }).click()
  await expect(sides.getByRole('region', { name: 'BLUFOR' })).toContainText('BLUFOR · 5 players')
  await expect(sides.getByRole('region', { name: 'OPFOR' })).toContainText('OPFOR · 5 players')
  await expect(page.getByTestId('friends-line')).toHaveText('Friends who asked to play together stay in one squad. 2 pairs moved to keep them together.')

  const walkUp = await page.evaluate(async (eventId) => {
    const token = window.localStorage.getItem('fc_token')
    const h = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }
    const res = await fetch(`/plan/api/field-events/${eventId}/walk-ups`, { method: 'POST', headers: h, body: JSON.stringify({ name: 'Walk Up', callsign: 'WALKUP' }) })
    return (await res.json()) as { side: string }
  }, made.eventId)
  expect(walkUp.side).toBe('BLUFOR')   // 5 and 5: a tie goes to the first side
  await page.reload()
  await expect(sides.getByRole('region', { name: 'BLUFOR' })).toContainText('BLUFOR · 6 players')
  await expect(page.getByTestId('send-card')).toContainText('Two games, BLUFOR and OPFOR, the evening before')
  const text = await page.getByTestId('field-event-page').innerText()
  expect(text).not.toMatch(/\bK0\d\b|#\d{3,}|playWith|FieldEvent|notSent|inTracking/)
})

/* K03, the sign-up page (#1090). The organizer publishes sign-up from K02. Two players with no account sign up
 * on the public page: Ana names nobody, Ben names Ana's callsign in "Play with". Each one confirms the email with
 * the code, and the details they typed before the code are kept. The field puts Ben on Ana's side, and K02 counts
 * them as one friend group. The page has no waiver tick box and no side picker. */
test('K03: sign-up with no account, the field picks the side, and play with links friends', async ({ page, request }) => {
  const stamp = Date.now() % 1000000
  await signIn(page, `field.k03.${stamp}@example.com`, 'field-owner-password')
  await expect(page.getByRole('heading', { name: 'Account made' })).toBeVisible()
  await page.getByLabel('Name').fill('Dee Marsh')
  await page.getByRole('button', { name: 'Continue' }).click()
  await expect(page).not.toHaveURL(/welcome/)
  const made = await page.evaluate(async () => {
    const token = window.localStorage.getItem('fc_token')
    const h = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }
    const ok = async (r: Promise<Response>, what: string) => {
      const x = await r
      if (!x.ok) throw new Error(`${what}: ${x.status} ${await x.text()}`)
      return x
    }
    const field = (await (await ok(fetch('/plan/api/fields', { method: 'POST', headers: h, body: JSON.stringify({ name: 'Cedar Hill Airsoft', location: 'Bastrop, TX' }) }), 'field')).json()) as { id: string }
    await ok(fetch(`/plan/api/fields/${field.id}`, { method: 'PUT', headers: h, body: JSON.stringify({ name: 'Cedar Hill Airsoft', location: 'Bastrop, TX', waiverUrl: 'https://cedarhill.example/waiver' }) }), 'waiver')
    const ev = (await (await ok(fetch(`/plan/api/fields/${field.id}/events`, {
      method: 'POST', headers: h,
      body: JSON.stringify({ name: 'Winter Op 2027', startsOn: '2027-01-16', startsAtTime: '10:00', endsAtTime: '15:00', timeZone: 'America/Chicago' }),
    }), 'event')).json()) as { id: string; planIds: string[] }
    // One player on BLUFOR already, so the smaller side is OPFOR and the friend rule has to do the work for Ben.
    await ok(fetch(`/plan/api/field-events/${ev.id}/walk-ups`, { method: 'POST', headers: h, body: JSON.stringify({ name: 'Early Bird', callsign: 'EARLY' }) }), 'walk-up')
    return { fieldId: field.id, eventId: ev.id }
  })

  // Not published: the page does not exist yet.
  await page.goto(`/plan/fields/${made.fieldId}/events/${made.eventId}`)
  expect((await request.get(`/plan/api/sign-up/${made.eventId}`)).status()).toBe(404)
  await page.getByTestId('publish-sign-up').click()
  await expect(page.getByTestId('sign-up-link')).toContainText('Copy sign-up link')
  expect((await request.get(`/plan/api/sign-up/${made.eventId}`)).status()).toBe(200)

  async function signUp(email: string, name: string, callsign: string, playWith: string) {
    await page.evaluate(() => { window.localStorage.clear(); window.sessionStorage.clear() })
    await page.goto(`/plan/events/${made.eventId}/sign-up`)
    await expect(page.getByRole('heading', { name: 'Sign up' })).toBeVisible()
    await page.getByLabel('Email').fill(email)
    await page.getByLabel('Password', { exact: true }).fill('player-password-10')
    await page.getByLabel(/^Name/).fill(name)
    await page.getByLabel(/^Callsign/).fill(callsign)
    if (playWith) await page.getByLabel('Play with (optional)').fill(playWith)
    await page.getByRole('button', { name: 'Continue: confirm my email' }).click()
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
    await expect(page.getByTestId('signed-up')).toContainText(`You are signed up, ${callsign}`)
  }

  // The page itself: no tick box, the side is not the player's choice, the waiver is a link.
  await page.evaluate(() => { window.localStorage.clear() })
  await page.goto(`/plan/events/${made.eventId}/sign-up`)
  await expect(page.getByTestId('sign-up-fields')).toBeVisible()
  await expect(page.getByRole('checkbox')).toHaveCount(0)
  await expect(page.getByLabel('Side')).toBeDisabled()
  await expect(page.getByTestId('waiver-link')).toHaveAttribute('href', 'https://cedarhill.example/waiver')
  const text = await page.getByTestId('sign-up-page').innerText()
  expect(text).not.toMatch(/\bK0\d\b|#\d{3,}|playWith|emergencyContact|FieldEvent|signedUp/)
  expect(text).toContain('OPFOR')

  await signUp(`ana.k03.${stamp}@example.com`, 'Ana Diaz', `ANA${stamp}`, '')
  await signUp(`ben.k03.${stamp}@example.com`, 'Ben Cole', `BEN${stamp}`, `ana${stamp}`)

  // The organizer's view: Ana went to the smaller side (OPFOR), and Ben went with her.
  await page.evaluate(() => { window.localStorage.clear() })
  await signIn(page, `field.k03.${stamp}@example.com`, 'field-owner-password')
  await page.goto(`/plan/fields/${made.fieldId}/events/${made.eventId}`)
  const sides = page.getByTestId('event-sides')
  await expect(sides.getByRole('region', { name: 'BLUFOR' })).toContainText('BLUFOR · 1 player')
  await expect(sides.getByRole('region', { name: 'OPFOR' })).toContainText('OPFOR · 2 players')
  const groups = await page.evaluate(async (id) => {
    const h = { Authorization: `Bearer ${window.localStorage.getItem('fc_token')}` }
    return ((await (await fetch(`/plan/api/field-events/${id}`, { headers: h })).json()) as { friendGroups: number }).friendGroups
  }, made.eventId)
  expect(groups).toBe(1)
})

/*
 * #1382, P01 → P02b on the real stack. A new player joins by link signed out, is sent to confirm the email,
 * types the code, and the join finishes there. The roster row must have the name, callsign and team typed on
 * P01, not the email and no callsign (the acceptance run of #1070 found the confirm page sent `{}`). A fresh
 * owner and a fresh plan, so the seeded Raven roster and BARON's plan list stay as other tests expect.
 */
test('P01 → P02b → P04: a new player who joins by link keeps the name, callsign and team (#1382), and gets the app links (#1385)', async ({ page, request }) => {
  const stamp = Date.now() % 1000000
  const owner = `owner.p01.${stamp}@example.com`
  await signIn(page, owner, 'plan-owner-password')
  await expect(page.getByRole('heading', { name: 'Account made' })).toBeVisible()
  await page.getByLabel('Name').fill('Rhea Stone')
  await page.getByRole('button', { name: 'Continue' }).click()
  await expect(page).not.toHaveURL(/welcome/)
  const made = await page.evaluate(async (side) => {
    const h = { Authorization: `Bearer ${window.localStorage.getItem('fc_token')}`, 'Content-Type': 'application/json' }
    const ok = async (r: Promise<Response>, what: string) => {
      const x = await r
      if (!x.ok) throw new Error(`${what}: ${x.status} ${await x.text()}`)
      return x
    }
    const plan = (await (await ok(fetch('/plan/api/plans', { method: 'POST', headers: h, body: JSON.stringify({ eventName: 'OP: P01 CHECK', sideName: side }) }), 'plan')).json()) as { id: string }
    const link = (await (await ok(fetch(`/plan/api/plans/${plan.id}/recruiting/link`, { method: 'POST', headers: h }), 'link')).json()) as { slug: string }
    await ok(fetch(`/plan/api/plans/${plan.id}/recruiting/settings`, { method: 'PATCH', headers: h, body: JSON.stringify({ approveOffListJoins: false }) }), 'settings')
    return { planId: plan.id, slug: link.slug }
  }, `Task Force Foxtrot ${stamp}`)

  // The player: signed out, a new email, the P01 form, then the code.
  const player = `wolf.foxtrot.${stamp}@example.com`
  const callsign = `WFOX${stamp}`
  await page.evaluate(() => { window.localStorage.clear(); window.sessionStorage.clear() })
  await page.goto(`/plan/join/${made.slug}`)
  await expect(page.getByTestId('join-form-fields')).toBeVisible()
  await page.getByLabel('Email').fill(player)
  await page.getByLabel('Password', { exact: true }).fill('player-password-10')
  await page.getByLabel(/^Name/).fill('Wolf Foxtrot')
  await page.getByLabel(/^Callsign/).fill(callsign)
  await page.getByLabel(/^Team/).fill('Foxtrot Rangers')
  await page.getByRole('button', { name: 'Continue: confirm my email' }).click()
  await expect(page.getByRole('heading', { name: 'Check your email' })).toBeVisible()
  let code = ''
  await expect(async () => {
    const mails = await (await request.get(`/plan/api/dev/outbox?to=${encodeURIComponent(player)}`)).json()
    code = (mails[0]?.text.match(/(\d{3}) (\d{3})/) ?? []).slice(1).join('')
    expect(code).toHaveLength(6)
  }).toPass()
  await page.getByLabel('Digit 1').click()
  await page.keyboard.insertText(code)
  await page.getByRole('button', { name: 'Confirm' }).click()
  await expect(page.getByRole('heading', { name: 'Email confirmed' })).toBeVisible()

  // #1385: Continue opens P04 on the join page, with the store links from the server settings
  // (Send__AppStoreUrl / Send__PlayStoreUrl in docker-compose.yml), not My plans.
  await page.getByRole('button', { name: 'Continue' }).click()
  await expect(page).toHaveURL(new RegExp(`/plan/join/${made.slug}$`))
  await expect(page.getByTestId('state-joined')).toBeVisible()
  const tracking = page.getByTestId('get-tracking')
  await expect(tracking).toContainText('Get BLUFOR Tracking')
  await expect(tracking.getByRole('link', { name: 'App Store' })).toHaveAttribute('href', 'https://apps.example.invalid/blufor')
  await expect(tracking.getByRole('link', { name: 'Google Play' })).toHaveAttribute('href', 'https://play.example.invalid/blufor')
  await expect(page.getByTestId('open-my-page')).toHaveAttribute('href', `/plan/plans/${made.planId}/home`)

  // The leader's view: the row has what the player typed.
  await page.evaluate(() => { window.localStorage.clear(); window.sessionStorage.clear() })
  await signIn(page, owner, 'plan-owner-password')
  const row = await page.evaluate(async ({ id, email }) => {
    const h = { Authorization: `Bearer ${window.localStorage.getItem('fc_token')}` }
    const r = (await (await fetch(`/plan/api/plans/${id}/roster?perPage=200`, { headers: h })).json()) as {
      players: { email: string | null; name: string; callsign: string | null; team: string | null }[]
    }
    return r.players.find((p) => p.email === email) ?? null
  }, { id: made.planId, email: player })
  expect(row, 'the player is on the roster').not.toBeNull()
  expect(row).toMatchObject({ name: 'Wolf Foxtrot', callsign, team: 'Foxtrot Rangers' })
  await page.goto(`/plan/plans/${made.planId}/roster`)
  await expect(page.getByText(callsign).first()).toBeVisible()
  await expect(page.getByText('Wolf Foxtrot').first()).toBeVisible()
})

/*
 * #1401 on the real stack: a full side with a waitlist. The waitlist goes through the same join form, the details
 * survive the email code, every page says WAITLIST, and the leader's roster has the name, callsign and team.
 */
test('P03 waitlist: a full side takes the waitlist through the join form and keeps the details (#1401)', async ({ page, request }) => {
  const stamp = Date.now() % 1000000
  const owner = `owner.p03.${stamp}@example.com`
  await signIn(page, owner, 'plan-owner-password')
  await expect(page.getByRole('heading', { name: 'Account made' })).toBeVisible()
  await page.getByLabel('Name').fill('Rhea Stone')
  await page.getByRole('button', { name: 'Continue' }).click()
  await expect(page).not.toHaveURL(/welcome/)
  const made = await page.evaluate(async (side) => {
    const h = { Authorization: `Bearer ${window.localStorage.getItem('fc_token')}`, 'Content-Type': 'application/json' }
    const ok = async (r: Promise<Response>, what: string) => {
      const x = await r
      if (!x.ok) throw new Error(`${what}: ${x.status} ${await x.text()}`)
      return x
    }
    const plan = (await (await ok(fetch('/plan/api/plans', { method: 'POST', headers: h, body: JSON.stringify({ eventName: 'OP: P03 CHECK', sideName: side }) }), 'plan')).json()) as { id: string }
    const preview = await (await ok(fetch(`/plan/api/plans/${plan.id}/import/preview-text`, { method: 'POST', headers: h, body: JSON.stringify({ text: 'Name,Email\nFirst In,first.in@example.com\n' }) }), 'preview')).json()
    await ok(fetch(`/plan/api/plans/${plan.id}/import/commit`, { method: 'POST', headers: h, body: JSON.stringify(preview) }), 'commit')
    const link = (await (await ok(fetch(`/plan/api/plans/${plan.id}/recruiting/link`, { method: 'POST', headers: h }), 'link')).json()) as { slug: string }
    await ok(fetch(`/plan/api/plans/${plan.id}/recruiting/settings`, { method: 'PATCH', headers: h, body: JSON.stringify({ cap: 1, waitlistWhenFull: true, approveOffListJoins: false }) }), 'settings')
    return { planId: plan.id, slug: link.slug }
  }, `Task Force Hotel ${stamp}`)

  const player = `wait.hotel.${stamp}@example.com`
  const callsign = `WAIT${stamp}`
  await page.evaluate(() => { window.localStorage.clear(); window.sessionStorage.clear() })
  await page.goto(`/plan/join/${made.slug}`)
  await expect(page.getByRole('heading', { name: /waitlist/ })).toBeVisible()
  await expect(page.getByTestId('waitlist-note')).toContainText('not on the side')
  await page.getByLabel('Email').fill(player)
  await page.getByLabel('Password', { exact: true }).fill('player-password-10')
  await page.getByLabel(/^Name/).fill('Wait Hotel')
  await page.getByLabel(/^Callsign/).fill(callsign)
  await page.getByLabel(/^Team/).fill('Hotel Group')
  await page.getByRole('button', { name: 'Continue: join the waitlist' }).click()
  await expect(page.getByRole('heading', { name: 'Check your email' })).toBeVisible()
  await expect(page.getByTestId('waitlist-outcome')).toContainText('you go on the waitlist')
  let code = ''
  await expect(async () => {
    const mails = await (await request.get(`/plan/api/dev/outbox?to=${encodeURIComponent(player)}`)).json()
    code = (mails[0]?.text.match(/(\d{3}) (\d{3})/) ?? []).slice(1).join('')
    expect(code).toHaveLength(6)
  }).toPass()
  await page.getByLabel('Digit 1').click()
  await page.keyboard.insertText(code)
  await page.getByRole('button', { name: 'Confirm' }).click()
  await page.getByRole('button', { name: 'Continue' }).click()
  await expect(page.getByTestId('waitlist-position')).toContainText('#1')
  await expect(page.getByTestId('state-joined')).toHaveCount(0)

  await page.evaluate(() => { window.localStorage.clear(); window.sessionStorage.clear() })
  await signIn(page, owner, 'plan-owner-password')
  const row = await page.evaluate(async ({ id, email }) => {
    const h = { Authorization: `Bearer ${window.localStorage.getItem('fc_token')}` }
    const r = (await (await fetch(`/plan/api/plans/${id}/roster?perPage=200`, { headers: h })).json()) as {
      players: { email: string | null; name: string; callsign: string | null; team: string | null; status: string | null }[]
    }
    return r.players.find((p) => p.email === email) ?? null
  }, { id: made.planId, email: player })
  expect(row).toMatchObject({ name: 'Wait Hotel', callsign, team: 'Hotel Group', status: 'Waitlisted' })
})
