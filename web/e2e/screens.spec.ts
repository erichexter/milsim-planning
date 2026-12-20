import { fileURLToPath } from 'node:url'
import { expect, test, type Page } from '@playwright/test'
import { BARON, SHADE, VIPER } from './fixture'

/* THE SCREENSHOT HARNESS (#985).
 *
 * One board ID in, two PNGs out: <ID>-1440.png and <ID>-390.png, named for the board so they sit
 * next to design/2026-12/boards/<slug>-*.png in a pull request and can be compared without anyone
 * working out which screenshot is which.
 *
 *   pnpm shots              every board below
 *   pnpm shots A01 DS2      just those two
 *
 * The IDs are the handles the issues use (A01, DS2). BOARDS maps each to the exported board PNG it
 * answers, so a shot can never quietly claim to be a board that does not exist: the id is checked
 * against that list before anything runs.
 */
const DIR = process.env.SCREENSHOTS_DIR
test.skip(!DIR, 'set SCREENSHOTS_DIR to take screenshots, or run: pnpm shots')

/* Which boards to shoot this run. Empty means all of them. Unknown ids are a failure rather than a
 * silent no-op -- a typo that shoots nothing and exits 0 is how you end up reviewing a PR against
 * screenshots that were never taken. */
const ONLY = (process.env.SHOTS_BOARDS ?? '')
  .split(/[\s,]+/)
  .filter(Boolean)
  .map((x) => x.toUpperCase())

const WIDTHS = [
  { w: 1440, h: 900 },
  { w: 390, h: 844 },
]

/** id -> the exported board PNG slug it answers. */
const BOARDS: Record<string, string> = {
  M01: 'm01-family-landing',
  M02: 'm02-family-landing',
  DS1: 'ds1-tokens-family',
  DS2: 'ds2-components',
  A01: 'a01-sign-in-or-create-account',
  A02: 'a02-new-account-confirm-and-name',
  A03: 'a03-sign-in-or-create-account',
  A04: 'a04-sign-in-errors-and-notices',
  O01: 'o01-my-plans',
  O02: 'o02-first-run-plan-your-side',
  O03: 'o03-my-plans',
  O04: 'o04-my-plans-loading',
  O05: 'o05-my-plans-could-not-load',
  S01: 's01-account-settings',
  S02: 's02-plan-and-billing-free-during-beta',
  /* No exported board yet: BUILD-PLAN 3.3 names it S05, "AI assistants and API tokens". The
   * screen follows the DS2 controls until one is drawn (#1015). */
  S05: 's05-api-tokens-no-board-yet',
  X01: 'x01-offline-banner-unsaved',
  C01: 'c01-plan-my-side-1-of-3-the-event',
  C05: 'c05-plan-my-side-1-of-3-the-event',
  C02: 'c02-plan-my-side-2-of-3-your-side',
  C03B: 'c03b-names-only-places-to-claim-facebook-list',
  C03: 'c03-plan-my-side-3-of-3-your-people-ticket-export',
  C03C: 'c03c-plan-my-side-3-of-3-paste-names-facebook-going-list',
  C03D: 'c03d-paste-again-names-already-on-the-list',
  R03: 'r03-import-csv-match-columns',
  R04: 'r04-import-csv-check-rows',
  A05: 'a05-co-leader-invite-confirm-email-accept',
  S03: 's03-raven-co-leaders-and-permissions',
  S04: 's04-danger-zone-withdraw-or-delete-raven-s-plan-desktop-1440',
  E01: 'e01-faction-overview-raven-desktop-1440',
  E02: 'e02-faction-overview-raven-mobile-390',
  E03: 'e03-no-access-roster-editing-unit-leader-desktop-1440',
  E04: 'e04-recruiting-raven-link-imports-cap',
  R01: 'r01-roster-raven-desktop-1440',
  R02: 'r02-roster-empty-desktop-1440',
  R06: 'r06-roster-mobile-390',
  P01: 'p01-join-task-force-raven-faction-link-desktop-1440',
  P02A: 'p02a-join-raven-no-account-yet-mobile-390',
  P02B: 'p02b-confirm-your-email-then-in-or-waiting-mobile-390',
  P03: 'p03-raven-full-closed-waiting-mobile-390',
  P03B: 'p03b-raven-waitlist-position-offer-expired-in-mobile-390',
  P03W: 'p03-raven-full-closed-waiting-mobile-390',
  P03C: 'p03-raven-full-closed-waiting-mobile-390',
  P04: 'p04-you-joined-raven-mobile-390',
  C04: 'c04-plan-my-side-done-raven-is-ready-desktop-1440',
  MP1: 'mp1-map-raven',
  P05: 'p05-my-assignment-player-home',
  P06: 'p06-my-assignment-player-home',
  MP2: 'mp2-map-editor-raven-s-ao-and-points',
  MP3: 'mp3-map-player-view-raven-mobile-390',
  C06: 'c06-copy-from-a-past-raven-plan-dialog',
  R05: 'r05-change-requests',
  P08: 'p08-request-a-squad-change',
  CM1: 'cm1-announcements',
  CM2: 'cm2-radio-raven-nets-channels-conflicts',
  G01: 'g01-send-raven-to-tracking-check-and-preview',
  G01R: 'g01-send-raven-to-tracking-check-and-preview',
  G02: 'g02-send-raven-to-tracking-confirm-dialog-desktop-1440',
  G02B: 'g02b-raven-send-scheduled-on-hold-desktop-1440',
  G06: 'g06-send-update-to-raven-s-game-desktop-1440',
  G03: 'g03-raven-in-tracking-link-sign-ins-updates',
  G04: 'g04-sending-raven-one-part-failed',
  G05: 'g05-game-day-who-on-raven-is-ready-from-tracking',
  H01: 'h01-units-builder-drag-and-drop-raven-desktop-1440',
  H02: 'h02-move-a-player-tap-not-drag-mobile-390',
  H03: 'h03-units-view-only-unit-leader-desktop-1440',
  B01: 'b01-briefing-editor-desktop-1440',
  B02: 'b02-briefing-player-view-desktop-1440',
  B03: 'b03-briefing-player-view-mobile-390',
  B04: 'b04-briefing-print-light-a4-794x1123',
  K00: 'k00-path-b-small-field-annual-event-the-field-page-desktop-1440',
  K01: 'k01-path-b-small-field-annual-event-copy-last-year-s-event-desktop-1440',
  K02: 'k02-path-b-small-field-annual-event-event-page-desktop-1440',
  K03: 'k03-path-b-small-field-annual-event-sign-up-page-desktop-1440',
}

for (const id of ONLY) {
  if (!(id in BOARDS)) {
    throw new Error(
      `SHOTS_BOARDS names '${id}', which is not a board this harness knows. Known: ${Object.keys(BOARDS).join(', ')}`,
    )
  }
}

const wanted = (id: string) => ONLY.length === 0 || ONLY.includes(id)

/**
 * Puts Raven's map in the same known state before an MP board is shot (#1027, #1029, #1030): the README's
 * sample AO (about 2.4 km², about 30 tiles) every time, its pack range, and exactly two checkpoints
 * (CP1, CP2) near its center. The boards share one plan, and the 1440 and 390 runs share it too, so a
 * board that only filled in what was missing showed whatever an earlier test had left (a map-sized AO,
 * a different count of points). Returns the plan's id.
 */
async function resetSampleMap(page: Page): Promise<string> {
  await page.goto('/plan/plans')
  const planId = await page.evaluate(async () => {
    const token = window.localStorage.getItem('fc_token')
    const h = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }
    const res = await fetch('/plan/api/plans', { headers: h })
    const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
    const id = body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? body.lead[0]?.id ?? null
    if (!id) return null
    const base = `/plan/api/plans/${id}`
    const ring = [[-97.8, 30.25], [-97.784, 30.25], [-97.784, 30.264], [-97.8, 30.264], [-97.8, 30.25]]
    const ok = async (r: Promise<Response>, what: string) => {
      const x = await r
      if (!x.ok) throw new Error(`${what}: ${x.status}`)
      return x
    }
    await ok(fetch(`${base}/map/boundary`, { method: 'PUT', headers: h, body: JSON.stringify({ type: 'Polygon', coordinates: [ring] }) }), 'boundary')
    await ok(fetch(`${base}/map/pack-range`, { method: 'PUT', headers: h, body: JSON.stringify({ minZoom: 13, maxZoom: 16 }) }), 'pack range')
    const before = (await (await ok(fetch(`${base}/map/pois`, { headers: h }), 'list points')).json()) as { pois: { wireId: number }[] }
    for (const p of before.pois) await ok(fetch(`${base}/map/pois/${p.wireId}`, { method: 'DELETE', headers: h }), 'delete point')
    const lon = -97.792, lat = 30.257, d = 0.003
    for (const [name, la, lo] of [['CP1', lat + d, lon + d], ['CP2', lat - d, lon - d]] as const)
      await ok(fetch(`${base}/map/pois`, {
        method: 'POST', headers: h,
        body: JSON.stringify({ icon: 'Objective', color: 0xc0392b, latE7: Math.round(la * 1e7), lonE7: Math.round(lo * 1e7), radiusM: 0, objective: true, name, audience: { scope: 'Faction' } }),
      }), 'add point')
    return id
  })
  if (!planId) throw new Error('this account leads no side, so there is no map to shoot')
  return planId
}

async function shot(page: Page, id: string, w: number) {
  if (!(id in BOARDS)) throw new Error(`shot() called with '${id}', which is not in BOARDS`)
  await page.waitForTimeout(250)
  await page.screenshot({ path: `${DIR}/${id}-${w}.png`, fullPage: true })
}

/** A shot of a dialog. A dialog is fixed to the window, so a full-page shot puts it in the wrong place on a tall page.
 * This makes the window tall enough for the dialog and takes the window. */
async function shotDialog(page: Page, id: string, w: number, testId: string) {
  if (!(id in BOARDS)) throw new Error(`shotDialog() called with '${id}', which is not in BOARDS`)
  await page.setViewportSize({ width: w, height: w > 600 ? 1000 : 1500 })
  await expect(page.getByTestId(testId)).toBeVisible()
  await page.waitForTimeout(400)
  await page.screenshot({ path: `${DIR}/${id}-${w}.png` })
}

/** A shot of one element, for a board that is a part of a page (the settings row). */
async function shotEl(page: Page, id: string, w: number, testId: string) {
  if (!(id in BOARDS)) throw new Error(`shotEl() called with '${id}', which is not in BOARDS`)
  await page.waitForTimeout(250)
  await page.getByTestId(testId).screenshot({ path: `${DIR}/${id}-${w}.png` })
}

/** The import fixtures, the same files e2e/import.spec.ts runs against. */
const TICKETS = fileURLToPath(new URL('./fixtures/kestrel-ridge-tickets.csv', import.meta.url))
const SIGNUPS = fileURLToPath(new URL('./fixtures/raven-signups-dec3.csv', import.meta.url))

/** A Facebook "Going" list, pasted whole: the status lines and the buttons come with it. */
const GOING_LIST = [
  'Going',
  '64 Going',
  'Dana Ruiz',
  'Going · 2 mutual friends',
  'Message',
  'Sam Patel',
  'Going',
  'Kai Lund',
  'Going · Bravo-6 Airsoft',
  'Add friend',
  'Rae Lin',
].join('\n')

/** Fills the sign-in form and presses Continue, with no wait for a session (A04 shoots a wrong password). */
async function submitSignIn(page: Page, email: string, password: string) {
  await page.goto('/plan/sign-in')
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Continue' }).click()
}

async function signIn(page: Page, email = BARON.email, password = BARON.password) {
  await submitSignIn(page, email, password)
  /* Wait until the sign-in has stored the token. Without this the next page.goto aborts the in-flight
   * POST /auth/enter (ERR_ABORTED in the CI trace for #1197), the page has no session and lands back on
   * the sign-in form, and "My plans" never shows. It is a race in the test, not in the app. */
  await page.waitForFunction(() => !!window.localStorage.getItem('fc_token'))
}

/**
 * Signs out whoever is signed in, then signs in as SHADE, a plain player on Raven (#1047, review M1b m2).
 *
 * THE PLAYER BOARDS ARE SHOT AS A PLAIN PLAYER. They were shot as BARON, the owner, so a shot could not show
 * what a player gets, and B1 (no player could open any player page) never showed in a screenshot. The check
 * that the staff rows are not in the sidebar makes each player shot a test of B1 too.
 */
async function signInAsPlayer(page: Page) {
  await page.evaluate(() => window.localStorage.clear())
  await signIn(page, SHADE.email, SHADE.password)
}

/** A plain player's sidebar has no staff rows (#1245): they would open pages the API refuses. */
async function expectPlayerShell(page: Page) {
  await expect(page.getByRole('link', { name: 'My place' }).first()).toBeVisible()
  await expect(page.getByRole('link', { name: 'Recruiting' })).toHaveCount(0)
  await expect(page.getByRole('link', { name: 'Roster' })).toHaveCount(0)
}

/** Raven's plan id for whoever is signed in: a side they lead, or one they play in. */
async function ravenPlanId(page: Page): Promise<string | null> {
  await page.goto('/plan/plans')
  return page.evaluate(async () => {
    const token = window.localStorage.getItem('fc_token')
    const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
    const body = (await res.json()) as { lead?: { id: string; sideName: string }[]; playIn?: { id: string; sideName: string }[] }
    const all = [...(body.lead ?? []), ...(body.playIn ?? [])]
    return all.find((x) => x.sideName.includes('Raven'))?.id ?? null
  })
}

/**
 * The join link of Raven, as the server made it (P01, P02a, P02b, P04).
 *
 * ASKED FOR, NOT TYPED IN. The link was `raven-kestrel-ridge` until M7 (#1230) put a random tail on it,
 * so a guess cannot find a side. The harness kept the old fixed slug, got "no such link" and shot
 * nothing. It signs in as BARON to ask, so a caller that needs nobody signed in clears storage after.
 */
async function ravenSlug(page: Page): Promise<string> {
  await signIn(page)
  const slug = await page.evaluate(async () => {
    const h = { Authorization: `Bearer ${window.localStorage.getItem('fc_token')}` }
    const res = await fetch('/plan/api/plans', { headers: h })
    if (!res.ok) return null
    const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
    const id = body.lead.find((x) => x.sideName.includes('Raven'))?.id
    if (!id) return null
    // POST makes the link, or returns the one that exists.
    const link = await fetch(`/plan/api/plans/${id}/recruiting/link`, { method: 'POST', headers: h })
    return link.ok ? ((await link.json()) as { slug: string | null }).slug : null
  })
  if (!slug) throw new Error('Raven has no join link, so there is no join page to shoot')
  return slug
}

/** G01 and G02 (#1050, #1054): gives Raven an AO, a passed tile test and a start time once, so the send check has rows to show. */
async function giveRavenACheck(page: Page): Promise<string | null> {
  return page.evaluate(async () => {
    const token = window.localStorage.getItem('fc_token')
    const h = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }
    const res = await fetch('/plan/api/plans', { headers: h })
    const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
    const id = body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? body.lead[0]?.id ?? null
    if (!id) return null
    const base = `/plan/api/plans/${id}`
    const summary = (await (await fetch(`${base}/map/summary`, { headers: h })).json()) as { hasAo: boolean }
    if (!summary.hasAo) {
      const ring = [[-97.8, 30.25], [-97.784, 30.25], [-97.784, 30.264], [-97.8, 30.264], [-97.8, 30.25]]
      await fetch(`${base}/map/boundary`, { method: 'PUT', headers: h, body: JSON.stringify({ type: 'Polygon', coordinates: [ring] }) })
      await fetch(`${base}/map/tile-test`, { method: 'POST', headers: h })
    }
    const plan = (await (await fetch(base, { headers: h })).json()) as Record<string, unknown>
    /* No fixed fallback date (#1388): a fixed day passes, and then the shot shows an event that is over.
     * The seed puts the event 9 days out, so a missing date gets the same distance. */
    const day = (n: number) => new Date(Date.now() + n * 86_400_000).toISOString().slice(0, 10)
    if (!plan.startsAtTime || !plan.endsAtTime || !plan.timeZone)
      await fetch(base, {
        method: 'PUT', headers: h,
        body: JSON.stringify({ ...plan, startsOn: plan.startsOn ?? day(9), endsOn: plan.endsOn ?? day(10), startsAtTime: '09:00', endsAtTime: '13:00', timeZone: 'America/Chicago' }),
      })
    return id
  })
}

/** Signs in and returns Task Force Raven's id. A hard-coded id shoots an error panel the day it drifts. */
async function ravenPlan(page: Page): Promise<string> {
  await signIn(page)
  await page.goto('/plan/plans')
  await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()
  const planId = await page.evaluate(async () => {
    const token = window.localStorage.getItem('fc_token')
    const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
    const body = (await res.json()) as { lead: { id: string; sideName: string; eventName: string }[] }
    /* KESTREL RIDGE, the side with the seeded roster on it. Two plans carry the Raven side name,
     * and the other one is empty: importing into it shows every row as new and no updates at all,
     * which is a different screen from the board. */
    return body.lead.find((x) => x.eventName.includes('KESTREL RIDGE'))?.id
      ?? body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? body.lead[0]?.id ?? null
  })
  if (!planId) throw new Error('this account leads no side, so there is nothing to import into')
  return planId
}

for (const { w, h } of WIDTHS) {
  test.describe(`${w}`, () => {
    test.use({ viewport: { width: w, height: h } })

    /* DS1 and DS2 first. Neither needs an account, so when sign-in is broken these are still the
     * shots that come out -- and a token or contrast regression is exactly the kind of fault that
     * breaks sign-in and the design boards together. */
    /* M01/M02, the landing page. Signed OUT -- that is the whole point of it, and a signed-in
     * session would redirect to My plans and photograph the wrong screen entirely. */
    test('M01/M02 landing', async ({ page }) => {
      test.skip(!wanted('M01') && !wanted('M02'), 'not in SHOTS_BOARDS')
      await page.goto('/plan/')
      await expect(page.getByTestId('landing')).toBeVisible()

      /* #1085: the product picture must have LOADED, not just be in the page. A 404 or a CSP block
       * leaves a broken-image box that still counts as visible. */
      const pic = page.getByTestId('landing-product').locator('img')
      await pic.scrollIntoViewIfNeeded()
      await expect.poll(() => pic.evaluate((i: HTMLImageElement) => i.naturalWidth)).toBeGreaterThan(0)
      await expect(page.getByRole('heading', { name: 'Run your side like a unit.' })).toBeVisible()
      // M01 is the desktop board, M02 the mobile one, and they carry DIFFERENT copy.
      if (wanted('M01')) await shot(page, 'M01', w)
      if (wanted('M02')) await shot(page, 'M02', w)
    })

    /* O02 needs an account with NO plans, so it makes a fresh one rather than signing in as
     * BARON, who leads Raven. Shooting O02 as a leader with plans would photograph O01. */
    test('O02 first run', async ({ page }) => {
      test.skip(!wanted('O02'), 'not in SHOTS_BOARDS')
      const email = `first.run${w}.${Date.now() % 100000}@example.com`
      await signIn(page, email, 'first-run-password')
      await expect(page.getByRole('heading', { name: 'Account made' })).toBeVisible()
      await page.getByLabel('Name').fill('Sam Reed')
      await page.getByRole('button', { name: 'Continue' }).click()
      await page.goto('/plan/plans')
      await expect(page.getByTestId('first-run')).toBeVisible()
      await expect(page.getByRole('heading', { name: 'Run your side like a unit' })).toBeVisible()
      await shot(page, 'O02', w)
    })

    /* S03 (#1010). BARON leads Raven, so this signs in as him and opens the side's settings. The
     * plan sidebar is #1009's, so this shoots the panel. */
    /* A05 (#1010). BARON invites somebody who has no account yet, then that person opens the link.
     * A brand new account has an unconfirmed address, which is exactly the state the board draws:
     * step 1 "Confirm your email first", step 2 accept or decline. */
    test('A05 co-leader invite', async ({ page }) => {
      test.skip(!wanted('A05'), 'not in SHOTS_BOARDS')
      const invitee = `co.lead${w}.${Date.now() % 100000}@example.com`

      await signIn(page)
      await page.goto('/plan/plans')
      /* Wait for the list to RENDER before asking the API. Going straight to evaluate raced the
       * sign-in: the token was not in storage yet, the call came back 401 with an empty body, and
       * res.json() threw "Unexpected end of JSON input". It failed at 1440 and passed at 390. */
      await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()

      const token = await page.evaluate(async (email) => {
        const auth = { Authorization: `Bearer ${window.localStorage.getItem('fc_token')}` }
        const plansRes = await fetch('/plan/api/plans', { headers: auth })
        if (!plansRes.ok) return null
        const plans = await plansRes.json()
        const planId = plans.lead?.[0]?.id
        if (!planId) return null
        const res = await fetch(`/plan/api/plans/${planId}/staff/invites`, {
          method: 'POST',
          headers: { ...auth, 'Content-Type': 'application/json' },
          body: JSON.stringify({ email }),
        })
        if (!res.ok) return null
        /* READ THE LINK FROM THE EMAIL, as the invitee does. The reply carried the token until B2
         * (#1225): now the token goes out only by email, and the development outbox holds it. */
        const box = await fetch(`/plan/api/dev/outbox?to=${encodeURIComponent(email)}`)
        const mails = box.ok ? ((await box.json()) as { text: string }[]) : []
        for (const m of mails) {
          const found = /staff-invite\/([A-Za-z0-9_-]+)/.exec(m.text)
          if (found) return found[1]
        }
        return null
      }, invitee)
      if (!token) throw new Error('the invitation was not made or not emailed, so there is no A05 to shoot')

      // Now as the invited person, who has no account until they sign in.
      await page.context().clearCookies()
      await page.evaluate(() => window.localStorage.clear())
      await signIn(page, invitee, 'invited-password')
      await page.goto(`/plan/staff-invite/${token}`)

      await expect(page.getByTestId('invite-heading')).toContainText('asks you to co-lead')
      await shot(page, 'A05', w)
    })

    test('S03 co-leaders and permissions', async ({ page }) => {
      test.skip(!wanted('S03'), 'not in SHOTS_BOARDS')
      await signIn(page)
      await page.goto('/plan/plans')

      const planId = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
        const body = (await res.json()) as { lead: { id: string; sideName: string; eventName: string }[] }
        return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? body.lead[0]?.id ?? null
      })
      if (!planId) throw new Error('this account leads no side, so there are no faction settings to shoot')

      await page.goto(`/plan/plans/${planId}/settings`)
      await expect(page.getByTestId('faction-settings')).toBeVisible()

      /* WITHDRAW ANY PENDING INVITATION FIRST. The A05 shot invites somebody on every run and the
       * dev database keeps them, so S03 filled with rows of test debris that are not on the board.
       * A shot filed against a board has to be comparable to it. */
      for (;;) {
        const all = page.getByRole('button', { name: 'Withdraw' })
        const before = await all.count()
        if (before === 0) break
        /* Wait on the COUNT, not on the button. After a click the list re-renders and .first()
         * resolves to the NEXT row, which is visible, so toBeHidden never passes. */
        await all.first().click()
        await expect(all).toHaveCount(before - 1)
      }

      /* REAL rows, not an empty table. A loaded page whose staff never arrived looks like a side
       * with no leaders rather than a broken fetch. */
      await expect(page.getByTestId('staff-rows').locator('tr')).not.toHaveCount(0)
      await shot(page, 'S03', w)
    })

    /* S04 (#1068), the Danger zone. The board draws a side that is IN TRACKING, and the dev seed has none. So
     * this puts Raven there with the dev-only /api/dev/game-day route (state=changes: a finished send, the
     * plan's date not moved) and takes it out again in `finally` (#1191). It still fails by name if the side
     * is not "inTracking": a shot of "not in Tracking yet" filed against this board would be a different
     * screen. The shot only reads; it never presses Withdraw. */
    test('S04 danger zone', async ({ page }) => {
      test.skip(!wanted('S04'), 'not in SHOTS_BOARDS')
      await signIn(page)
      try {
        await devState(page, 'changes')
        await s04(page)
      } finally {
        await devState(page, null)
      }
    })
    async function s04(page: Page): Promise<void> {
      await page.goto('/plan/plans')
      const planId = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
        const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
        return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? body.lead[0]?.id ?? null
      })
      if (!planId) throw new Error('this account leads no side, so there is no Danger zone to shoot')

      await page.goto(`/plan/plans/${planId}/settings/danger`)
      await expect(page.getByTestId('danger-zone')).toBeVisible()
      await expect(
        page.getByTestId('withdraw-card').getByRole('button', { name: /^Withdraw / }),
        'the side is not in Tracking, so this would not be the board\'s screen (see the comment above this test)',
      ).toBeVisible()
      await expect(page.getByTestId('delete-card').getByRole('button', { name: /delete plan/i })).toBeDisabled()
      await shot(page, 'S04', w)
    }

    /* E04 recruiting (#1003). BARON leads Raven, so this signs in as him and walks to the side's
     * Recruiting page the way a leader does. The plan sidebar is #1009's, so this shoots the
     * panel. */
    test('E04 recruiting', async ({ page }) => {
      test.skip(!wanted('E04'), 'not in SHOTS_BOARDS')
      await signIn(page)
      await page.goto('/plan/plans')

      /* ASK THE API for the id rather than clicking through. The plan page that would carry a
       * link is #1009's and does not exist yet, so there is nothing to click. Hard-coding a
       * fixture id instead would shoot a "could not be loaded" panel the day it drifts, and a
       * red board reads as a design decision in a pull request. */
      const planId = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
        const body = (await res.json()) as { lead: { id: string; sideName: string; eventName: string }[] }
        return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? body.lead[0]?.id ?? null
      })
      if (!planId) throw new Error('this account leads no side, so there are no faction settings to shoot')

      if (!planId) throw new Error('this account leads no side, so there is no Recruiting page to shoot')

      await page.goto(`/plan/plans/${planId}/recruiting`)
      await expect(page.getByTestId('recruiting')).toBeVisible()

      /* The board shows an OPEN link, so make one if this side has none. Shooting the empty
       * state against a board that shows a live link would read as a missing feature. */
      const make = page.getByRole('button', { name: /make the link/i })
      if (await make.isVisible().catch(() => false)) await make.click()
      await expect(page.getByTestId('join-link')).toBeVisible()

      /* The panel must have REAL numbers in it. Without this the shot can be a loaded page whose
       * counts never arrived, which looks like an empty side rather than a broken fetch. */
      await expect(page.getByTestId('recruiting-counts')).toHaveText(/^\d+ on /)
      await shot(page, 'E04', w)
    })

    /* E01/E02 (#1009). BARON leads Raven, so this signs in as him and opens the workspace home.
     * One screen answers both: E01 is the desktop board (sidebar), E02 the phone one (tabs). */
    test('E01/E02 faction overview', async ({ page }) => {
      test.skip(!wanted('E01') && !wanted('E02'), 'not in SHOTS_BOARDS')
      await signIn(page)
      await page.goto('/plan/plans')
      await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()

      const planId = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
        const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
        return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? body.lead[0]?.id ?? null
      })
      if (!planId) throw new Error('this account leads no side, so there is no overview to shoot')

      await page.goto(`/plan/plans/${planId}`)
      await expect(page.getByTestId('overview')).toBeVisible()

      /* REAL numbers in the cards, not a loaded page whose counts never arrived. The seed side has
       * players, so a blank "0" here means the overview fetch is broken, not an empty side. */
      await expect(page.getByTestId('stat-signed-up')).toHaveText(/\d/)

      if (wanted('E01')) await shot(page, 'E01', w)
      if (wanted('E02')) await shot(page, 'E02', w)
    })

    /* E03 (#1009). VIPER is a squad leader on Raven, not staff. Opening an edit route (Recruiting)
     * shows the no-access card, which is the board. It is a desktop board, so it shoots at 1440. */
    test('E03 no access for a unit leader', async ({ page }) => {
      test.skip(!wanted('E03'), 'not in SHOTS_BOARDS')
      /* VIPER, not the default BARON: BARON is staff, so the edit route opens for him and the
         no-access card the board shows never renders. */
      await signIn(page, VIPER.email, VIPER.password)
      await page.goto('/plan/plans')

      const planId = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
        const body = (await res.json()) as { lead: { id: string; sideName: string }[]; playIn: { id: string; sideName: string }[] }
        const all = [...(body.lead ?? []), ...(body.playIn ?? [])]
        return all.find((x) => x.sideName.includes('Raven'))?.id ?? all[0]?.id ?? null
      })
      if (!planId) throw new Error('VIPER is on no side, so there is no E03 to shoot')

      await page.goto(`/plan/plans/${planId}/recruiting`)
      await expect(page.getByTestId('plan-no-access')).toBeVisible()
      await expect(page.getByTestId('no-access-heading')).toContainText('Roster editing is for')
      await shot(page, 'E03', w)
    })

    /* C01 and C05 (#993). One screen answers both: C01 is the desktop board, C05 the phone one.
     * Signed in, because Plan my side is behind the session. */
    test('C01/C05 plan my side, step 1', async ({ page }) => {
      test.skip(!wanted('C01') && !wanted('C05'), 'not in SHOTS_BOARDS')
      await signIn(page)
      await page.goto('/plan/plans/new')
      await expect(page.getByTestId('plan-step-event')).toBeVisible()

      /* Fill it the way the board draws it. An empty form is a different screen from the board
       * it is filed against, and it would hide the time zone line entirely. */
      await page.getByLabel(/^Event name/).fill('OP: KESTREL RIDGE')
      await page.getByLabel(/^Game starts/).fill('2026-12-12')
      await page.getByLabel('Start time').fill('09:00')
      await page.getByLabel(/^Ends/).fill('2026-12-13')
      await page.getByLabel('End time').fill('13:00')
      await page.getByLabel(/^Gate opens/).fill('06:30')
      await page.getByLabel(/^Field/).fill('Kestrel Ranch, Dripping Springs, TX')
      await page.getByLabel(/^Event website/).fill('kestrelranch.example/kestrel-ridge')

      // The zone line must have resolved, or the shot shows a guess that never ran.
      await expect(page.getByTestId('zone-line')).toContainText('Central')

      if (wanted('C01')) await shot(page, 'C01', w)
      if (wanted('C05')) await shot(page, 'C05', w)
    })

    /* C02 (#994), step 2. It walks THROUGH step 1, because step 2 reads the draft step 1 writes.
     * Jumping straight to the URL would shoot the "start with the event first" state. */
    test('C02 plan my side, step 2', async ({ page }) => {
      test.skip(!wanted('C02'), 'not in SHOTS_BOARDS')
      await signIn(page)
      await page.goto('/plan/plans/new')
      await expect(page.getByTestId('plan-step-event')).toBeVisible()

      await page.getByLabel(/^Event name/).fill('OP: KESTREL RIDGE')
      await page.getByLabel(/^Game starts/).fill('2026-12-12')
      await page.getByLabel(/^Field/).fill('Kestrel Ranch, Dripping Springs, TX')
      await page.getByRole('button', { name: 'Next: your side' }).click()

      await expect(page.getByTestId('plan-step-side')).toBeVisible()
      await page.getByLabel(/^Side name/).fill('Task Force Raven')
      await page.getByLabel(/^Short name/).fill('Raven')
      await page.getByLabel(/^Cap/).fill('200')
      await page.getByLabel(/^Co-leaders/).fill('jo.park@example.com')
      await page.getByLabel(/^About how many/).fill('200')

      // The event name must have carried across, or the shot shows a draft that never loaded.
      await expect(page.getByText('OP: KESTREL RIDGE')).toBeVisible()
      await shot(page, 'C02', w)
    })

    /* C03b (#1002). The board shows a list with names already on it, so this pastes a few first:
     * an empty table is a different screen from the one it is filed against. */
    test('C03b places to claim', async ({ page }) => {
      test.skip(!wanted('C03B'), 'not in SHOTS_BOARDS')
      await signIn(page)
      await page.goto('/plan/plans')
      await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()

      const planId = await page.evaluate(async () => {
        const auth = { Authorization: `Bearer ${window.localStorage.getItem('fc_token')}` }
        const plans = await (await fetch('/plan/api/plans', { headers: auth })).json()
        const id = plans.lead?.[0]?.id
        if (!id) return null

        /* Names with no addresses, which is what C03b is about. Pasted through the real routes,
         * so the shot shows what the product actually stores. */
        const text = 'Omar Haddad\nTom Reed\nSam Patel\nRae Lin'

          /* PASTE ONLY IF THEY ARE NOT ALREADY THERE.
           *
           * Without this the harness pastes the same four names on EVERY run. Three runs on
           * 2026-12-06 left each name three times, so the board showed twelve rows where it
           * should show four. The committed shot was right and every re-run was wrong, which is
           * the worst way for a screenshot to be wrong: a reviewer who re-runs it sees a screen
           * that does not match the pull request.
           *
           * The duplicates are a product fault too, filed as #1147: the import adds them without
           * a word. This harness must not depend on that being fixed, and must not hide it. */
          const seen = await fetch(`/plan/api/plans/${id}/recruiting/places`, { headers: auth })
          if (seen.ok) {
            const view = (await seen.json()) as { places?: { status: unknown; name: unknown }[] }
            const open = new Set(
              (view.places ?? [])
                .filter((x) => String(x.status).toLowerCase() === 'open')
                .map((x) => String(x.name).trim().toLowerCase()),
            )
            const wanted = text.split('\n').map((n) => n.trim().toLowerCase())
            /* Return the PLAN ID, not null. The caller reads this value as the plan to shoot, and
               null reads as "setup failed". My first version returned null here and the shot
               failed with "could not set up the places to claim: null". */
            if (wanted.every((n) => open.has(n))) return id
          }
        const pre = await fetch(`/plan/api/plans/${id}/import/preview-text`, {
          method: 'POST', headers: { ...auth, 'Content-Type': 'application/json' },
          body: JSON.stringify({ text }),
        })
    if (!pre.ok) return `preview failed: ${pre.status}`
        const preview = await pre.json()
        const res = await fetch(`/plan/api/plans/${id}/import/commit`, {
          method: 'POST', headers: { ...auth, 'Content-Type': 'application/json' },
          body: JSON.stringify(preview),
        })
        /* CHECK THE COMMIT. Ignoring it is how this shot reported success against an empty
         * table: the setup failed and the harness never looked. */
        if (!res.ok) return `commit failed: ${res.status} ${(await res.text()).slice(0, 120)}`
        const made = await res.json()
        if (!made.placesToClaim) {
          return `commit made no places. rows=${preview.summary.sourceRowCount} after side filter=${preview.summary.afterSideFilter}`
        }
        return id
      })
      if (!planId || !/^[0-9a-f-]{36}$/i.test(planId)) {
        throw new Error(`could not set up the places to claim: ${planId}`)
      }

      await page.goto(`/plan/plans/${planId}/recruiting/places`)
      await expect(page.getByTestId('places-to-claim')).toBeVisible()

      // REAL rows. An empty table is a different screen from the board it answers.
      await expect(page.getByTestId('place-rows').locator('tr')).not.toHaveCount(0)
      await shot(page, 'C03B', w)
    })

    /* C03 and C03c (#1001), step 3 of Plan my side. It opens TASK FORCE RAVEN's own third step
     * rather than walking the wizard, which would make a new plan on every run and fill My plans
     * with debris that shows up on the O01 shot.
     *
     * Nothing here is stored: a preview has no write path, and neither shot presses the button
     * that would commit one. That is what makes these two idempotent. */
    test('C03 your people, ticket export', async ({ page }) => {
      test.skip(!wanted('C03'), 'not in SHOTS_BOARDS')
      const planId = await ravenPlan(page)
      await page.goto(`/plan/plans/${planId}/people`)
      await expect(page.getByTestId('plan-step-people')).toBeVisible()

      await page.getByLabel('Ticket export file').setInputFiles(TICKETS)

      /* REAL COUNTS, not a loaded page whose preview never arrived. An empty summary photographs
       * as a feature that does nothing. */
      await expect(page.getByTestId('people-counts')).toContainText(/\d+ Raven rows/)
      await expect(page.getByTestId('buyer-example')).toContainText('3 players')
      await shot(page, 'C03', w)
    })

    test('C03c your people, pasted names', async ({ page }) => {
      test.skip(!wanted('C03C'), 'not in SHOTS_BOARDS')
      const planId = await ravenPlan(page)
      await page.goto(`/plan/plans/${planId}/people`)
      await expect(page.getByTestId('plan-step-people')).toBeVisible()

      await page.getByTestId('source-paste').click()
      await page.getByLabel(/Going/).fill(GOING_LIST)

      await expect(page.getByTestId('kept-names')).toContainText('Dana Ruiz')
      await expect(page.getByTestId('people-counts')).toContainText(/\d+ lines/)
      await shot(page, 'C03C', w)
    })

    /* C03d (#1147): BARON pastes the Going list again, with two names added. The first four must
     * already be open places, so the setup pastes them through the real routes first. That commit
     * is safe to repeat: the server skips names already on the list, which is what this board is
     * about. The shot itself presses nothing, so a re-run changes nothing. */
    test('C03d names already on the list', async ({ page }) => {
      test.skip(!wanted('C03D'), 'not in SHOTS_BOARDS')
      const planId = await ravenPlan(page)
      const setup = await page.evaluate(async (id) => {
        const auth = { Authorization: `Bearer ${window.localStorage.getItem('fc_token')}` }
        const pre = await fetch(`/plan/api/plans/${id}/import/preview-text`, {
          method: 'POST', headers: { ...auth, 'Content-Type': 'application/json' },
          body: JSON.stringify({ text: 'Omar Haddad\nTom Reed\nSam Patel\nRae Lin' }),
        })
        if (!pre.ok) return `preview failed: ${pre.status}`
        const res = await fetch(`/plan/api/plans/${id}/import/commit`, {
          method: 'POST', headers: { ...auth, 'Content-Type': 'application/json' },
          body: JSON.stringify(await pre.json()),
        })
        return res.ok ? 'ok' : `commit failed: ${res.status}`
      }, planId)
      expect(setup).toBe('ok')

      await page.goto(`/plan/plans/${planId}/people`)
      await expect(page.getByTestId('plan-step-people')).toBeVisible()
      await page.getByTestId('source-paste').click()
      await page.getByLabel(/Going/).fill('Omar Haddad\nTom Reed\nsam patel\nRae Lin\nJo Park\nLee Moss')

      // The question must be on screen with the real names in it, or this is C03c again.
      await expect(page.getByTestId('already-on-list-names')).toContainText('Sam Patel')
      await shot(page, 'C03D', w)
    })

    /* R03 and R04 (#1001). The plan sidebar around them is #1009's, so these shoot the panel, as
     * the E04 and S03 shots do. Neither step writes anything. */
    test('R03 match columns', async ({ page }) => {
      test.skip(!wanted('R03'), 'not in SHOTS_BOARDS')
      const planId = await ravenPlan(page)
      await page.goto(`/plan/plans/${planId}/roster/import`)
      await expect(page.getByTestId('roster-import')).toBeVisible()

      await page.getByLabel('Roster file').setInputFiles(SIGNUPS)
      // REAL rows. A table with no columns in it is a different screen from the board.
      await expect(page.getByTestId('column-rows').locator('tr')).toHaveCount(7)
      await shot(page, 'R03', w)
    })

    test('R04 check rows', async ({ page }) => {
      test.skip(!wanted('R04'), 'not in SHOTS_BOARDS')
      const planId = await ravenPlan(page)
      await page.goto(`/plan/plans/${planId}/roster/import`)
      await expect(page.getByTestId('roster-import')).toBeVisible()

      await page.getByLabel('Roster file').setInputFiles(SIGNUPS)
      await expect(page.getByTestId('column-rows').locator('tr')).toHaveCount(7)
      await page.getByRole('button', { name: /^Check 40 rows$/ }).click()

      await expect(page.getByTestId('check-counts')).toBeVisible()
      await expect(page.getByTestId('check-rows').locator('tr')).not.toHaveCount(0)
      await shot(page, 'R04', w)
    })

    test('DS1 tokens', async ({ page }) => {
      test.skip(!wanted('DS1'), 'not in SHOTS_BOARDS')
      await page.goto('/plan/gallery/tokens')
      await expect(page.getByTestId('tokens')).toBeVisible()
      /* The swatches are read from the running stylesheet, so an empty list here means the tokens
       * did not resolve -- and a blank board PNG would otherwise look like a design decision. */
      await expect(page.getByTestId('color-count')).not.toHaveText('(0)')
      /* #1118: the radius tokens were declared and then bypassed, so Tailwind pruned them and this
       * group came up empty. Components now use them; an empty group means someone bypassed them again. */
      await expect(page.getByTestId('radius-count')).not.toHaveText('(0)')
      await shot(page, 'DS1', w)
    })

    test('DS2 components', async ({ page }) => {
      test.skip(!wanted('DS2'), 'not in SHOTS_BOARDS')
      await page.goto('/plan/gallery')
      await expect(page.getByTestId('gallery')).toBeVisible()
      await expect(page.getByRole('heading', { name: 'DS2 components' })).toBeVisible()
      await shot(page, 'DS2', w)
    })

    test('A01/A03 sign in', async ({ page }) => {
      test.skip(!wanted('A01') && !wanted('A03'), 'not in SHOTS_BOARDS')
      await page.goto('/plan/sign-in')
      await expect(page.getByRole('heading', { name: 'Sign in to BLUFOR' })).toBeVisible()
      // One screen answers both boards: A01 is the desktop board, A03 the mobile one.
      if (wanted('A01')) await shot(page, 'A01', w)
      if (wanted('A03')) await shot(page, 'A03', w)
    })

    test('A04 sign-in errors and notices', async ({ page }) => {
      test.skip(!wanted('A04'), 'not in SHOTS_BOARDS')
      await submitSignIn(page, BARON.email, 'not-the-password')
      await expect(page.getByText(/That password does not match/)).toBeVisible()
      await shot(page, 'A04', w)
    })

    test('A02 account made, then name', async ({ page }) => {
      test.skip(!wanted('A02'), 'not in SHOTS_BOARDS')
      const email = `jordan.fry${w}.${Date.now() % 100000}@example.com`
      await signIn(page, email, 'jordan-fry-password')
      await expect(page.getByRole('heading', { name: 'Account made' })).toBeVisible()
      await expect(page.getByText(`New account for ${email}.`)).toBeVisible()
      await page.getByLabel('Name').fill('Jordan Fry')
      await shot(page, 'A02', w)
    })

    test('O01/O03 list, O04 loading, O05 could not load', async ({ page }) => {
      test.skip(
        !wanted('O01') && !wanted('O03') && !wanted('O04') && !wanted('O05'),
        'not in SHOTS_BOARDS',
      )
      await signIn(page)
      await expect(page.getByRole('heading', { name: /^Sides I lead · \d+$/ })).toBeVisible()
      // O01 is the desktop board, O03 the mobile one. They are different compositions.
      if (wanted('O01')) await shot(page, 'O01', w)
      if (wanted('O03')) await shot(page, 'O03', w)

      if (wanted('O04')) {
        await page.route('**/plan/api/plans', () => new Promise(() => {}))
        await page.reload()
        await expect(page.getByLabel('Loading your plans')).toBeVisible()
        await page.waitForTimeout(3200)
        await shot(page, 'O04', w)
        await page.unroute('**/plan/api/plans')
      }

      if (wanted('O05')) {
        await page.route('**/plan/api/plans', (r) =>
          r.fulfill({
            status: 500,
            contentType: 'application/json',
            body: JSON.stringify({ error: 'x', reason: 'serverError', errorId: '7f3a-91c2' }),
          }),
        )
        await page.reload()
        await expect(page.getByRole('heading', { name: 'Your plans did not load' })).toBeVisible({ timeout: 8000 })
        await shot(page, 'O05', w)
      }
    })

    test('S01 account settings, X01 offline', async ({ page, context }) => {
      test.skip(!wanted('S01') && !wanted('X01'), 'not in SHOTS_BOARDS')
      await signIn(page)
      await expect(page.getByText('Sides I lead')).toBeVisible()
      await page.goto('/plan/settings/account')
      await expect(page.getByRole('heading', { name: 'Account', exact: true })).toBeVisible()
      /* The delete card lists what BARON owns, so wait for that to load before the shot. A skeleton
       * in its place would be a different screen from the board it is filed against. BARON leads
       * Raven, so the owned list is never empty and this line is the one it ends on. */
      if (wanted('S01')) {
        await expect(page.getByText('To keep a plan, add a co-leader first.')).toBeVisible()
        await shot(page, 'S01', w)
      }

      if (wanted('X01')) {
        await page.getByLabel('Name').fill(`${BARON.displayName} (${BARON.callsign})`)
        await context.setOffline(true)
        await expect(page.getByText(/You are offline/)).toBeVisible()

        /* The board draws X01 with the LEAVE DIALOG OPEN, not just the banner -- it is the one
         * screen where being offline and being about to lose work meet, and the dialog carries
         * the sentence explaining why nothing saved. A screenshot of the banner alone is a
         * different screen from the board it is filed against. */
        await page.evaluate(() => window.scrollTo(0, 0))
        if (w > 600) await page.getByRole('link', { name: 'My plans' }).click()
        else await page.getByRole('link', { name: 'BLUFOR Planning home' }).click()
        await expect(page.getByText('Leave without saving?')).toBeVisible()
        await expect(page.getByText(/Save draft is off until you reconnect/)).toBeVisible()

        await shot(page, 'X01', w)
        await context.setOffline(false)
      }
    })

    test('S02 plan and billing', async ({ page }) => {
      test.skip(!wanted('S02'), 'not in SHOTS_BOARDS')
      await signIn(page)
      await expect(page.getByText('Sides I lead')).toBeVisible()
      await page.goto('/plan/settings/billing')
      await expect(page.getByRole('heading', { name: 'Plan and billing', exact: true })).toBeVisible()
      await expect(page.getByText('Free during beta')).toBeVisible()
      /* REAL tiles, not a skeleton. BARON leads Raven, so the sides-planned count is at least one and
       * the shot shows the "This year" row the board draws. */
      await expect(page.getByTestId('stat-sides-planned')).toContainText(/\d/)
      await shot(page, 'S02', w)
    })

    test('S05 API tokens', async ({ page }) => {
      test.skip(!wanted('S05'), 'not in SHOTS_BOARDS')
      await signIn(page)
      await expect(page.getByText('Sides I lead')).toBeVisible()
      await page.goto('/plan/settings/tokens')
      await expect(page.getByRole('heading', { name: 'API tokens', exact: true })).toBeVisible()
      /* With a token made, so the shot shows the show-once panel and a row in the list rather
       * than an empty page. Each width makes its own, named for the width. */
      await page.getByLabel(/Name/).fill(`Claude on my laptop (${w})`)
      await page.getByRole('button', { name: 'Create token' }).click()
      await expect(page.getByTestId('token-made')).toBeVisible()
      await expect(page.getByTestId('token-rows')).toBeVisible()
      await shot(page, 'S05', w)
    })

    /* CM1 (#1034). Shot as the board draws it: a message written, with whatever this side has
     * sent so far listed beside it. Nothing is sent here, so a run never mails the fixture. */
    test('CM1 announcements', async ({ page }) => {
      test.skip(!wanted('CM1'), 'not in SHOTS_BOARDS')
      await signIn(page)
      await page.goto('/plan/plans')
      const planId = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
        const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
        return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? body.lead[0]?.id ?? null
      })
      if (!planId) throw new Error('this account leads no side, so there is no Announcements page to shoot')
      await page.goto(`/plan/plans/${planId}/announcements`)
      await expect(page.getByTestId('announcements')).toBeVisible()
      await expect(page.getByTestId('audiences')).toBeVisible()
      await page.getByLabel('Subject').fill('Gate moves to 06:30 Saturday')
      await page.getByLabel('Message').fill('The event moved the gate to 06:30. Game start (09:00) does not change.\n\nRaven forms up at FOB North at 08:15.')
      await shot(page, 'CM1', w)
    })

    /* CM2 (#1032). The board shows nets with one conflict and the marshal net, so the shot sets
     * that up through the API -- ONLY when the side has no nets yet, so a second run does not add
     * a second set (the C03b lesson). */
    /* H01, the Units builder (#1020). BARON leads Raven, and the dev seed gives KESTREL RIDGE its
     * command element, a platoon and squads with players, so the shot shows a real structure. The
     * page edits, so it signs in as a leader (RequireStaff would show E03 to a unit leader). */
    /* #1081: the shot adds platoons up to 10, so it shows the platoon picker that replaced the board's
     * "Scroll right: 3 more platoons". It picks the first platoon, and deletes what it added. */
    test('H01 units builder', async ({ page }) => {
      test.skip(!wanted('H01'), 'not in SHOTS_BOARDS')
      const planId = await ravenPlan(page)
      const added = await page.evaluate(async (planId) => {
        const token = window.localStorage.getItem('fc_token')
        const h = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }
        const tree = (await (await fetch(`/plan/api/plans/${planId}/units`, { headers: h })).json()) as {
          platoons: { isCommandElement: boolean }[]
        }
        const ids: string[] = []
        for (let i = tree.platoons.filter((p) => !p.isCommandElement).length + 1; i <= 10; i++) {
          const res = await fetch(`/plan/api/plans/${planId}/platoons`, { method: 'POST', headers: h, body: JSON.stringify({ name: `Platoon ${i}` }) })
          const { id } = (await res.json()) as { id: string }
          ids.push(id)
          await fetch(`/plan/api/plans/${planId}/platoons/${id}/squads`, { method: 'POST', headers: h, body: JSON.stringify({ name: `${i}-1` }) })
        }
        return ids
      }, planId)
      try {
        await page.goto(`/plan/plans/${planId}/units`)
        await expect(page.getByTestId('platoon-picker')).toBeVisible()
        const first = page.locator('section[data-testid^="platoon-"]').first()
        const firstId = ((await first.getAttribute('data-testid')) ?? '').replace('platoon-', '')
        if (w < 768) await page.getByTestId('platoon-pick-select').selectOption(firstId)
        else await page.getByTestId(`platoon-pick-${firstId}`).click()
        await shot(page, 'H01', w)
      } finally {
        await page.evaluate(async ({ planId, added }) => {
          const token = window.localStorage.getItem('fc_token')
          for (const id of added) await fetch(`/plan/api/plans/${planId}/platoons/${id}`, { method: 'DELETE', headers: { Authorization: `Bearer ${token}` } })
        }, { planId, added })
      }
    })

    /* H02 (#1021). The move control open on a player. At 390 that is the bottom sheet the board draws; at
     * 1440 it is the desktop menu. BARON, because moving is staff work. */
    test('H02 move a player', async ({ page }) => {
      test.skip(!wanted('H02'), 'not in SHOTS_BOARDS')
      const planId = await ravenPlan(page)
      await page.goto(`/plan/plans/${planId}/units`)
      await expect(page.getByTestId('units-page')).toBeVisible()
      /* A player's own button is move-<id>. The "Move all" select is move-all-<club> and comes
         first in the column, so a bare "move-" prefix clicks that select and opens no menu. */
      await page.getByTestId('not-assigned').locator('[data-testid^="move-"]:not([data-testid^="move-all-"])').first().click()
      await expect(page.getByTestId(w < 768 ? 'move-sheet' : 'move-menu')).toBeVisible()
      await shot(page, 'H02', w)
    })

    /* H03 (#1021). A unit leader's view. VIPER is a squad leader on Raven, so this is the same screen
     * the board draws for a platoon leader, with that leader's own squad in the banner. */
    test('H03 units view only', async ({ page }) => {
      test.skip(!wanted('H03'), 'not in SHOTS_BOARDS')
      await signIn(page, VIPER.email, VIPER.password)
      await page.goto('/plan/plans')
      const planId = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
        const body = (await res.json()) as { lead: { id: string; sideName: string }[]; playIn: { id: string; sideName: string }[] }
        const all = [...(body.lead ?? []), ...(body.playIn ?? [])]
        return all.find((x) => x.sideName.includes('Raven'))?.id ?? all[0]?.id ?? null
      })
      if (!planId) throw new Error('VIPER is on no side, so there is no H03 to shoot')
      await page.goto(`/plan/plans/${planId}/units`)
      await expect(page.getByTestId('units-view-only')).toBeVisible()
      await shot(page, 'H03', w)
    })

    test('CM2 radio', async ({ page }) => {
      test.skip(!wanted('CM2'), 'not in SHOTS_BOARDS')
      await signIn(page)
      await page.goto('/plan/plans')
      const planId = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const h = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }
        const plans = (await (await fetch('/plan/api/plans', { headers: h })).json()) as { lead: { id: string; sideName: string }[] }
        const id = plans.lead.find((x) => x.sideName.includes('Raven'))?.id ?? plans.lead[0]?.id
        if (!id) return null
        const view = (await (await fetch(`/plan/api/plans/${id}/radio`, { headers: h })).json()) as { nets: unknown[] }
        if (view.nets.length === 0) {
          const add = (net: object) => fetch(`/plan/api/plans/${id}/radio/nets`, { method: 'POST', headers: h, body: JSON.stringify(net) })
          await add({ name: 'Command', primaryChannel: 'GMRS20', alternateChannel: 'GMRS18' })
          await add({ name: 'Hammer', primaryChannel: 'FRS1', alternateChannel: 'FRS2' })
          await add({ name: 'Anvil', primaryChannel: 'FRS3', alternateChannel: 'FRS4' })
          await add({ name: 'Spear', primaryChannel: 'FRS3', alternateChannel: 'FRS6' })
          await fetch(`/plan/api/plans/${id}/radio/settings`, { method: 'PUT', headers: h, body: JSON.stringify({ region: 'US', marshalChannel: 'MURS1' }) })
        }
        return id
      })
      if (!planId) throw new Error('this account leads no side, so there is no Radio page to shoot')
      await page.goto(`/plan/plans/${planId}/radio`)
      await expect(page.getByTestId('nets')).toBeVisible()
      await shot(page, 'CM2', w)
    })

    /* B01 (#1023). The board shows a briefing with eight sections, one of them leaders only. The shot
     * builds that through the API, ONLY when the side has no sections yet, so a second run does not add
     * a second set. The board is 1440 wide: the phone shot is the same page stacked. */
    test('B01 briefing editor', async ({ page }) => {
      test.skip(!wanted('B01'), 'not in SHOTS_BOARDS')
      await signIn(page)
      await page.goto('/plan/plans')
      const planId = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const h = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }
        const plans = (await (await fetch('/plan/api/plans', { headers: h })).json()) as { lead: { id: string; sideName: string }[] }
        const id = plans.lead.find((x) => x.sideName.includes('Raven'))?.id ?? plans.lead[0]?.id
        if (!id) return null
        const url = `/plan/api/plans/${id}/info-sections`
        const have = (await (await fetch(url, { headers: h })).json()) as unknown[]
        if (have.length === 0) {
          const rows: [string, string, string][] = [
            ['Situation', 'everyone', 'Task Force Raven'], ['Mission (OPORD)', 'everyone', '## Task Force Raven\nHold Kestrel Ridge (OBJ HAMMER) from game start, Saturday 09:00, until ENDEX Sunday 13:00.\n\n## Scoring\n- Each radio relay held at the top of the hour: 1 point\n- OBJ HAMMER held at ENDEX: 10 points\n- Marshals decide ties'],
            ['Schedule', 'everyone', 'Gates 06:30'], ['Comms', 'everyone', 'Net 1'], ['SOP', 'everyone', 'Standing orders'],
            ['What to bring', 'everyone', 'Water'], ["Leaders' annex", 'leaders', 'Objectives'], ['Field rules', 'everyone', 'Pasted from the event rules'],
          ]
          for (const [title, audience, bodyMarkdown] of rows) {
            const made = (await (await fetch(url, { method: 'POST', headers: h, body: JSON.stringify({ title, bodyMarkdown, audience }) })).json()) as { id: string }
            if (title !== "Leaders' annex") await fetch(`${url}/${made.id}/publish`, { method: 'POST', headers: h })
          }
        }
        return id
      })
      if (!planId) throw new Error('this account leads no side, so there is no Briefing page to shoot')
      await page.goto(`/plan/plans/${planId}/briefing`)
      await expect(page.getByTestId('briefing-editor')).toBeVisible()
      await shot(page, 'B01', w)
    })

    /* B04 (#1025), the A4 print briefing. Two PNGs of the page at 1440 and 390, like every board, and the
     * PDF the browser makes from it at A4 (B04-a4.pdf), which is the thing the board actually is. Needs the
     * B01 shot's sections on the side: run B01 first on a fresh database, or write a briefing yourself. */
    test('B04 print briefing', async ({ page }) => {
      test.skip(!wanted('B04'), 'not in SHOTS_BOARDS')
      await signIn(page)
      await page.goto('/plan/plans')
      const planId = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const plans = (await (await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })).json()) as { lead: { id: string; sideName: string }[] }
        return (plans.lead.find((x) => x.sideName.includes('Raven')) ?? plans.lead[0])?.id ?? null
      })
      if (!planId) throw new Error('this account leads no side, so there is no briefing to print')
      await page.goto(`/plan/plans/${planId}/briefing/print`)
      await expect(page.getByTestId('brief-sheet')).toBeVisible()
      await shot(page, 'B04', w)
      if (w === 1440) {
        await page.emulateMedia({ media: 'print' })
        await page.pdf({ path: `${DIR}/B04-a4.pdf`, preferCSSPageSize: true, printBackground: true })
      }
    })

    /* R05 and the player's request page (#1038). The dev seed gives Raven two waiting requests.
     * BARON is on Raven's roster too (Command), so the request page has somebody to ask for; the
     * shot fills the form and sends nothing. */
    test('R05 P08 change requests', async ({ page }) => {
      test.skip(!wanted('R05') && !wanted('P08'), 'not in SHOTS_BOARDS')
      await signIn(page)
      await page.goto('/plan/plans')
      const planId = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
        const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
        return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? body.lead[0]?.id ?? null
      })
      if (!planId) throw new Error('this account leads no side, so there are no change requests to shoot')
      if (wanted('R05')) {
        await page.goto(`/plan/plans/${planId}/change-requests`)
        await expect(page.getByTestId('change-requests')).toBeVisible()
        await shot(page, 'R05', w)
      }
      if (wanted('P08')) {
        await signInAsPlayer(page)
        if ((await ravenPlanId(page)) !== planId) throw new Error('SHADE is not on Raven, so there is no P08 to shoot')
        await page.goto(`/plan/plans/${planId}/request-change`)
        await expect(page.getByTestId('request-change')).toBeVisible()
        await expectPlayerShell(page)
        const why = page.getByLabel('Why')
        if (await why.isVisible()) await why.fill('Please put me with my team Bravo-6 in 1-2.')
        await shot(page, 'P08', w)
      }
    })

    /* P05 and P06, the player home (#1037). SHADE's own row on Raven (1-1 Viper, from the dev seed) is the
     * assignment shown, in the shell a plain player gets. P05 is the phone board and P06 the desktop
     * one; both widths come out. */
    test('P05 P06 player home', async ({ page }) => {
      test.skip(!wanted('P05') && !wanted('P06'), 'not in SHOTS_BOARDS')
      await signIn(page, SHADE.email, SHADE.password)
      const planId = await ravenPlanId(page)
      if (!planId) throw new Error('SHADE is on no side, so there is no player home to shoot')
      await page.goto(`/plan/plans/${planId}/home`)
      await expect(page.getByTestId('unit-card')).toBeVisible()
      await expectPlayerShell(page)
      if (wanted('P05')) await shot(page, 'P05', w)
      /* The narrow phones, 360 and 320 (#1080): the issue asks for P05 at both, next to the board. */
      if (wanted('P05') && w <= 600) {
        for (const n of [360, 320]) {
          await page.setViewportSize({ width: n, height: 844 })
          await expect(page.getByTestId('unit-card')).toBeVisible()
          await shot(page, 'P05', n)
        }
        await page.setViewportSize({ width: w, height: 844 })
      }
      if (wanted('P06')) await shot(page, 'P06', w)
    })

    /* B02 and B03, the briefing as a player reads it (#1024). The shot needs "changed" markers, which exist only
     * when a section was published AFTER the reader's last visit. So: make sure the briefing exists (B01's
     * rows, if the side has none), let SHADE record a visit, then publish Mission and Schedule again as BARON.
     * SHADE, a plain player, reads it, in the shell a player gets (#1047, m2). */
    test('B02 B03 briefing player view', async ({ page }) => {
      test.skip(!wanted('B02') && !wanted('B03'), 'not in SHOTS_BOARDS')
      await signIn(page)
      await page.goto('/plan/plans')
      const planId = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const h = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }
        const plans = (await (await fetch('/plan/api/plans', { headers: h })).json()) as { lead: { id: string; sideName: string }[] }
        const id = plans.lead.find((x) => x.sideName.includes('Raven'))?.id ?? plans.lead[0]?.id
        if (!id) return null
        const url = `/plan/api/plans/${id}/info-sections`
        type Row = { id: string; title: string; publishedAt: string | null }
        let rows = (await (await fetch(url, { headers: h })).json()) as Row[]
        if (rows.length === 0) {
          for (const [title, audience] of [['Situation', 'everyone'], ['Mission (OPORD)', 'everyone'], ['Schedule', 'everyone'], ['Comms', 'everyone'], ["Leaders' annex", 'leaders']]) {
            const made = (await (await fetch(url, { method: 'POST', headers: h, body: JSON.stringify({ title, bodyMarkdown: `${title} for Task Force Raven.`, audience }) })).json()) as { id: string }
            await fetch(`${url}/${made.id}/publish`, { method: 'POST', headers: h })
          }
          rows = (await (await fetch(url, { headers: h })).json()) as Row[]
        }
        return id
      })
      if (!planId) throw new Error('this account leads no side, so there is no briefing to shoot')
      // The marker is "changed since YOUR last visit", so the visit is SHADE's, before BARON publishes again.
      await signInAsPlayer(page)
      await page.evaluate(async (id) => {
        const h = { Authorization: `Bearer ${window.localStorage.getItem('fc_token')}` }
        await fetch(`/plan/api/plans/${id}/info-sections/visit`, { method: 'POST', headers: h })
      }, planId)
      await page.evaluate(() => window.localStorage.clear())
      await signIn(page)
      await page.evaluate(async (id) => {
        const h = { Authorization: `Bearer ${window.localStorage.getItem('fc_token')}` }
        const url = `/plan/api/plans/${id}/info-sections`
        const rows = (await (await fetch(url, { headers: h })).json()) as { id: string; title: string }[]
        for (const r of rows.filter((x) => x.title === 'Mission (OPORD)' || x.title === 'Schedule'))
          await fetch(`${url}/${r.id}/publish`, { method: 'POST', headers: h })
      }, planId)
      await signInAsPlayer(page)
      await page.goto(`/plan/plans/${planId}/briefing/read`)
      await expect(page.getByTestId('briefing-reader')).toBeVisible()
      await expect(page.getByTestId('briefing-sub')).toContainText('changed since your last visit')
      await expectPlayerShell(page)
      if (wanted('B02')) await shot(page, 'B02', w)
      if (wanted('B03')) await shot(page, 'B03', w)
    })

    /* C06 (#1039). The dialog over step 1, as the board draws it. BARON led Raven before (the dev
     * seed has two of his plans), so the list has something in it. Nothing is copied: the copy runs
     * only when step 2 makes a plan, and this shot never gets there. */
    test('C06 copy from a past plan', async ({ page }) => {
      test.skip(!wanted('C06'), 'not in SHOTS_BOARDS')
      await signIn(page)
      await expect(page.getByText('Sides I lead')).toBeVisible()
      await page.goto('/plan/plans/new')
      await page.getByRole('button', { name: 'Copy from a past plan' }).click()
      await expect(page.getByTestId('copy-parts')).toBeVisible()
      await shot(page, 'C06', w)
    })

    /* MP2, the map editor (#1028): Tracking's editor, vendored, on Raven's plan. */
    test('MP2 map editor', async ({ page }) => {
      test.skip(!wanted('MP2'), 'not in SHOTS_BOARDS')
      await signIn(page)
      const planId = await resetSampleMap(page)
      /* The trace layer (#1029): a field map drawn in the browser (a canvas, so the harness ships
       * no file), uploaded and pinned by its corners around the README's sample AO, once. */
      const traced = await page.evaluate(async (id) => {
        const token = window.localStorage.getItem('fc_token')
        const h = { Authorization: `Bearer ${token}` }
        const base = `/plan/api/plans/${id}/map/trace`
        let t = await fetch(base, { headers: h })
        if (t.status === 204) {
          const c = document.createElement('canvas')
          c.width = 1200; c.height = 900
          const g = c.getContext('2d')!
          g.fillStyle = '#e9e2cf'; g.fillRect(0, 0, 1200, 900)
          g.strokeStyle = '#7a5c2e'; g.lineWidth = 14; g.beginPath(); g.moveTo(80, 820); g.bezierCurveTo(400, 500, 700, 600, 1150, 90); g.stroke()
          g.fillStyle = '#2f6b3a'; for (let i = 0; i < 40; i++) { g.beginPath(); g.arc((i * 271) % 1200, (i * 157) % 900, 26, 0, 7); g.fill() }
          g.fillStyle = '#b22'; g.font = 'bold 60px sans-serif'; g.fillText('OBJ 1', 520, 380)
          const blob: Blob = await new Promise((r) => c.toBlob((b) => r(b!), 'image/png'))
          const form = new FormData(); form.append('file', blob, 'kestrel-field-map.png')
          await fetch(base, { method: 'POST', headers: h, body: form })
          for (let i = 0; i < 60; i++) { t = await fetch(base, { headers: h }); if ((await t.clone().json()).status !== 'converting') break; await new Promise((r) => setTimeout(r, 500)) }
          const pins = [[0, 0, 30.2655, -97.8035], [1200, 0, 30.2655, -97.7805], [0, 900, 30.2485, -97.8035]]
            .map(([x, y, lat, lon]) => ({ x, y, latE7: Math.round(lat * 1e7), lonE7: Math.round(lon * 1e7) }))
          await fetch(`${base}/pins`, { method: 'PUT', headers: { ...h, 'Content-Type': 'application/json' }, body: JSON.stringify({ pins }) })
          for (let i = 0; i < 120; i++) { t = await fetch(base, { headers: h }); if ((await t.clone().json()).status !== 'tiling') break; await new Promise((r) => setTimeout(r, 500)) }
        }
        return t.status === 204 ? null : ((await t.json()) as { status: string }).status
      }, planId)
      if (traced !== 'ready') throw new Error(`the trace layer is ${traced}, not ready`)
      await page.goto(`/plan/plans/${planId}/map/edit`)
      await expect(page.locator('.editor-map canvas')).toBeVisible({ timeout: 20_000 })
      await expect(page.getByTestId('trace-status')).toContainText('3 of 3 pins placed')
      await page.waitForTimeout(1500)
      await shot(page, 'MP2', w)
      /* The offline state (#1083): the same screen with the network cut, filed beside the board. */
      await page.context().setOffline(true)
      await expect(page.getByTestId('map-paused')).toBeVisible()
      await page.screenshot({ path: `${DIR}/MP2-offline-${w}.png`, fullPage: true })
      await page.context().setOffline(false)
    })

    /* MP1, the map page (#1027), on Raven's plan. The sample AO and two checkpoints are put back
     * every time (resetSampleMap), and a CalTopo link is added when it is missing. Saving
     * the range runs the tile test against the real Satellite tiles, as a leader's save would. */
    test('MP1 map page', async ({ page }) => {
      test.skip(!wanted('MP1'), 'not in SHOTS_BOARDS')
      await signIn(page)
      const planId = await resetSampleMap(page)
      await page.evaluate(async (id) => {
        const token = window.localStorage.getItem('fc_token')
        const h = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }
        const files = (await (await fetch(`/plan/api/plans/${id}/map-resources`, { headers: h })).json()) as unknown[]
        if (files.length === 0)
          await fetch(`/plan/api/plans/${id}/map-resources/external`, {
            method: 'POST',
            headers: h,
            body: JSON.stringify({ externalUrl: 'https://caltopo.com/m/KESTREL', friendlyName: 'CalTopo team map' }),
          })
      }, planId)
      await page.goto(`/plan/plans/${planId}/map`)
      await expect(page.getByTestId('side-map')).toBeVisible()
      await expect(page.getByTestId('row-Zoom range')).toContainText('tiles')
      await expect(page.getByText('CalTopo team map')).toBeVisible()
      await page.waitForTimeout(1500)
      await shot(page, 'MP1', w)
    })

    /* MP3, the player map view (#1030), on the sample AO and its two checkpoints (resetSampleMap). */
    test('MP3 player map view', async ({ page }) => {
      test.skip(!wanted('MP3'), 'not in SHOTS_BOARDS')
      await signIn(page)
      const planId = await resetSampleMap(page)
      await signInAsPlayer(page)
      await page.goto(`/plan/plans/${planId}/map/player`)
      await expect(page.getByTestId('player-map-canvas').locator('canvas')).toBeVisible({ timeout: 20_000 })
      await expectPlayerShell(page)
      await expect(page.getByTestId('map-point').filter({ hasText: /^CP[12]$/ })).toHaveCount(2)
      await page.waitForTimeout(1500)
      await shot(page, 'MP3', w)
    })

    /* G01, the send check and preview (#1050), on Raven's plan. The dev seed has no AO and no start
     * time, so this gives Raven both once (the README's sample AO, its tile test, a Saturday start), and
     * the shot shows whatever the seed's roster and units then make of the other rows. */
    test('G01 send check', async ({ page }) => {
      test.skip(!wanted('G01'), 'not in SHOTS_BOARDS')
      await signIn(page)
      await page.goto('/plan/plans')
      const planId = await giveRavenACheck(page)
      if (!planId) throw new Error('this account leads no side, so there is no check to shoot')
      await page.goto(`/plan/plans/${planId}/send`)
      await expect(page.getByTestId('check')).toBeVisible()
      await expect(page.getByTestId('row-ao')).toBeVisible()
      await expect(page.getByTestId('preview')).toBeVisible()
      await page.waitForTimeout(500)
      await shot(page, 'G01', w)
    })

    /* The setting row, G03 and G05 (#1207). The dev stack has no real Tracking game, so these three put Raven
     * in "sent, and it is game day" through the dev-only /api/dev/game-day route and take it out again in
     * `finally`, so no later shot sees a sent side. The fake Tracking's game has Raven's 1-1 and 1-3 squad
     * leaders signed in and 1-2's not, so one squad is covered and one is not. The setting is "At least one
     * per squad": the shots must show the per-squad view, which is the new one. */
    for (const [id, name] of [['G01R', 'the Tracking setting row'], ['G03', 'G03 Tracking summary'], ['G05', 'G05 game day']] as const) {
      test(`${id} ${name}`, async ({ page }) => {
        test.skip(!wanted(id), 'not in SHOTS_BOARDS')
        await signIn(page)
        await page.goto('/plan/plans')
        const planId = await page.evaluate(async (sent) => {
          const token = window.localStorage.getItem('fc_token')
          const h = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }
          const res = await fetch('/plan/api/plans', { headers: h })
          const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
          const id = body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? null
          if (!id) return null
          const set = await fetch(`/plan/api/plans/${id}/send/tracking-runners`, { method: 'PUT', headers: h, body: JSON.stringify({ setting: 'onePerSquad' }) })
          if (!set.ok) throw new Error(`setting the Tracking setting answered ${set.status}`)
          /* The setting row is on the page BEFORE a send; once sent, the page shows progress instead. */
          if (!sent) return id
          const seeded = await fetch('/plan/api/dev/game-day', { method: 'POST' })
          if (!seeded.ok) throw new Error(`the dev game-day route answered ${seeded.status}; is Dev__Seed on?`)
          return id
        }, id !== 'G01R')
        if (!planId) throw new Error('this account leads no Raven side')
        try {
          if (id === 'G01R') {
            await page.goto(`/plan/plans/${planId}/send`)
            await expect(page.getByTestId('runners')).toBeVisible()
            await shotEl(page, id, w, 'runners')
          } else if (id === 'G03') {
            await page.goto(`/plan/plans/${planId}/tracking`)
            await expect(page.getByTestId('squads')).toBeVisible()
            await expect(page.getByTestId('squads-covered')).toHaveText('2 of 3')
            await expect(page.getByTestId('squads-none')).toContainText('1-2 Dagger')
            await shot(page, id, w)
          } else {
            await page.goto(`/plan/plans/${planId}/game-day`)
            await expect(page.getByTestId('squad-list')).toBeVisible()
            const rows = page.getByTestId('squad-row')
            await expect(rows).toHaveCount(3)
            await expect(page.locator('[data-testid="squad-row"][data-covered="true"]')).toHaveCount(2)
            await expect(page.locator('[data-testid="squad-row"][data-covered="false"]')).toHaveCount(1)
            await shot(page, id, w)
          }
        } finally {
          await page.evaluate(async () => { await fetch('/plan/api/dev/game-day', { method: 'DELETE' }) })
        }
      })
    }

    /* G02, G02b and G06 (#1054, #1064 to #1066). G02 is the confirm dialog before a send, so it needs no seed. G02b needs
     * a send that waits for its time and is on hold, and G06 needs a send that finished with changes since. Both come
     * from the dev-only /api/dev/game-day route (state=hold, state=changes), which is removed again in `finally`. */
    async function devState(page: Page, state: string | null): Promise<void> {
      await page.goto('/plan/plans')
      await page.evaluate(async (st) => {
        const res = await fetch(st ? `/plan/api/dev/game-day?state=${st}` : '/plan/api/dev/game-day', { method: st ? 'POST' : 'DELETE' })
        if (!res.ok) throw new Error(`the dev route answered ${res.status}; is Dev__Seed on?`)
      }, state)
    }
    async function ravenId(page: Page): Promise<string> {
      const id = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
        const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
        return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? null
      })
      if (!id) throw new Error('this account leads no Raven side')
      return id
    }

    test('G02 confirm dialog', async ({ page }) => {
      test.skip(!wanted('G02'), 'not in SHOTS_BOARDS')
      await signIn(page)
      try {
        await devState(page, 'ready')
        const planId = await giveRavenACheck(page)
        await page.goto(`/plan/plans/${planId}/send`)
        await expect(page.getByTestId('check')).toBeVisible()
        /* NAME THE ROW THAT BLOCKS (#1191). "continue is disabled" did not say that the store-links row was red. */
        const blocking = await page.locator('[data-testid^="row-"]').evaluateAll((rows) =>
          rows.filter((r) => r.getAttribute('data-state') !== 'ok').map((r) => `${r.getAttribute('data-testid')}=${r.getAttribute('data-state')}: ${(r.textContent ?? '').slice(0, 80)}`))
        await expect(page.getByTestId('continue'), `rows not ok: ${blocking.join(' | ')}`).toBeEnabled()
        await page.getByTestId('continue').click()
        await expect(page.getByTestId('confirm-dialog')).toBeVisible()
        await shotDialog(page, 'G02', w, 'confirm-dialog')
      } finally {
        await devState(page, null)
      }
    })

    test('G02B send on hold', async ({ page }) => {
      test.skip(!wanted('G02B'), 'not in SHOTS_BOARDS')
      await signIn(page)
      try {
        await devState(page, 'hold')
        const planId = await ravenId(page)
        await page.goto(`/plan/plans/${planId}/send`)
        await expect(page.getByTestId('send-scheduled')).toBeVisible()
        await expect(page.getByTestId('hold-banner')).toBeVisible()
        await expect(page.getByTestId('send-card')).toHaveAttribute('data-state', 'hold')
        await shot(page, 'G02B', w)
      } finally {
        await devState(page, null)
      }
    })

    test('G06 send changes', async ({ page }) => {
      test.skip(!wanted('G06'), 'not in SHOTS_BOARDS')
      await signIn(page)
      try {
        const planId = await giveRavenACheck(page)
        await devState(page, 'changes')
        await page.goto(`/plan/plans/${planId}/tracking`)
        await page.getByTestId('review-and-send').click()
        await expect(page.getByTestId('send-changes')).toBeVisible()
        await expect(page.getByTestId('change-list')).toBeVisible()
        expect(await page.getByTestId('change').count()).toBeGreaterThanOrEqual(5)
        /* The amber "moved in Tracking" row (#1219). It needs the fake Tracking game to answer the field-move read
         * with Al Diaz in a different unit than the plan. If that read is empty the row is missing and this fails,
         * so the shot can never quietly show a G06 without its conflict. */
        await expect(page.getByTestId('conflict').first()).toBeVisible()
        await expect(page.getByTestId('send-changes-button')).toBeVisible()
        /* #1309: the screenshot must never show the two sentences no code keeps. Read the text before the shot. */
        const text = (await page.getByTestId('send-changes').innerText()).toLowerCase()
        expect(text).not.toContain('get a message')
        expect(text).not.toContain('announcement draft')
        await page.waitForTimeout(500)
        await shotDialog(page, 'G06', w, 'send-changes')
      } finally {
        await devState(page, null)
      }
    })

    /* G04, a send that did not finish (#1052). The dev seed has a stopped send on BARON's second plan
     * (OP: COLD STEEL), so this reads a real job from the API, nothing Tracking-side is needed. */
    test('G04 send stopped', async ({ page }) => {
      test.skip(!wanted('G04'), 'not in SHOTS_BOARDS')
      await signIn(page)
      await page.goto('/plan/plans')
      const planId = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
        const body = (await res.json()) as { lead: { id: string; eventName: string }[] }
        return body.lead.find((x) => x.eventName.includes('COLD STEEL'))?.id ?? null
      })
      if (!planId) throw new Error('the dev seed has no OP: COLD STEEL plan, so there is no stopped send to shoot')
      await page.goto(`/plan/plans/${planId}/send`)
      await expect(page.getByTestId('send-progress')).toBeVisible()
      await expect(page.getByTestId('part-points')).toHaveAttribute('data-state', 'failed')
      await expect(page.getByTestId('retry')).toBeVisible()
      await page.waitForTimeout(500)
      await shot(page, 'G04', w)
    })

    test('R01 R02 R06 roster', async ({ page }) => {
      test.skip(!wanted('R01') && !wanted('R02') && !wanted('R06'), 'not in SHOTS_BOARDS')
      await signIn(page)
      /* Land on the app before asking its API anything. Without this the fetch below runs
         before the session is on the page and comes back with an empty body. */
      await page.goto('/plan/plans')

      const planId = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
        const body = (await res.json()) as { lead: { id: string; sideName: string; eventName: string }[] }
        return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? body.lead[0]?.id ?? null
      })
      if (!planId) throw new Error('this account leads no side, so there is no roster to shoot')

      if (wanted('R01') || wanted('R06')) {
        await page.goto(`/plan/plans/${planId}/roster`)

        /* COUNT THE ROWS. An empty roster renders the same chrome as a full one, and a shot of
         * an empty table would pass every check here while showing none of the board. */
        const rows = w > 600 ? page.getByTestId('roster-rows') : page.getByTestId('roster-rows-mobile')
        await expect(rows).toBeVisible()
        const n = await rows.locator(w > 600 ? 'tr' : 'li').count()
        if (n < 3) throw new Error(`the roster shows ${n} players, so this is not the R01 board`)

        if (wanted('R01')) await shot(page, 'R01', w)
        /* R06 IS THE PHONE BOARD. At 1440 this page is the R01 table, so a file called R06-1440
         * would be the desktop screen under a mobile board's name. */
        if (wanted('R06') && w <= 600) await shot(page, 'R06', w)
      }

      if (wanted('R02')) {
        /* A side with nobody on it. The seeded plan has players, so the empty state cannot be
         * reached by navigating; this makes a plan that has never had an import. */
        const emptyId = await page.evaluate(async () => {
          const token = window.localStorage.getItem('fc_token')
          /* Reuse the side if a previous run already made it. Shooting twice must not leave
             two identical empty plans behind in the development database. */
          const mine = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
          if (mine.ok) {
            const body = (await mine.json()) as { lead: { id: string; sideName: string; eventName: string }[] }
            const found = body.lead.find((x) => x.sideName === 'Task Force Osprey')
            if (found) return found.id
          }
          const res = await fetch('/plan/api/plans', {
            method: 'POST',
            headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
            body: JSON.stringify({
              eventName: 'OP: KESTREL RIDGE',
              sideName: 'Task Force Osprey',
              startsOn: '2099-04-18',
            }),
          })
          if (!res.ok) return null
          const body = (await res.json()) as { id: string }
          return body.id
        })
        if (!emptyId) throw new Error('could not make a plan with no players, so R02 cannot be shot')

        await page.goto(`/plan/plans/${emptyId}/roster`)
        await expect(page.getByTestId('roster-empty')).toBeVisible()
        await expect(page.getByText('No players yet')).toBeVisible()
        await shot(page, 'R02', w)
      }
    })

    test('P01 P02a the join page', async ({ page }) => {
      test.skip(!wanted('P01') && !wanted('P02A'), 'not in SHOTS_BOARDS')

      /* NOBODY IS SIGNED IN. That is the whole point of this page: it is a link in a Facebook
         group, opened by somebody who has no account yet. Signing in first would shoot a screen
         no new player ever sees. */
      const slug = await ravenSlug(page)
      await page.context().clearCookies()
      await page.goto('/plan/')
      await page.evaluate(() => { window.localStorage.clear() })

      await page.goto(`/plan/join/${slug}`)
      await expect(page.getByTestId('join-page')).toBeVisible()

      /* COUNT WHAT IS ON IT. An empty hero and a missing form render the same chrome as a full
         page, and a shot of that would pass every check here while showing none of the board. */
      await expect(page.getByTestId('join-form-fields')).toBeVisible()
      await expect(page.getByTestId('who-sees-what')).toBeVisible()

      if (wanted('P01') && w > 600) await shot(page, 'P01', w)

      /* P02a is a phone board, but the issue (#1080) asks to see it at 1440 as well. */
      if (wanted('P02A') && w > 600) await shot(page, 'P02A', w)

      if (wanted('P02A') && w <= 600) {
        await shot(page, 'P02A', w)

        /* 320 px, which the issue asks for by name. It is the narrowest phone still in use, and
           a form that overflows there cannot be filled in at all. */
        await page.setViewportSize({ width: 320, height: 844 })
        await expect(page.getByTestId('join-form-fields')).toBeVisible()

        const overflows = await page.evaluate(() =>
          document.documentElement.scrollWidth > document.documentElement.clientWidth)
        expect(overflows, 'the join page must not scroll sideways at 320 px').toBe(false)

        await page.setViewportSize({ width: 360, height: 844 })
        await expect(page.getByTestId('join-form-fields')).toBeVisible()
        await shot(page, 'P02A', 360)
        await page.setViewportSize({ width: 320, height: 844 })
        await shot(page, 'P02A', 320)
        await page.setViewportSize({ width: w, height: 844 })
      }
    })

    test('P02b confirm your email, then in or waiting', async ({ page }) => {
      test.skip(!wanted('P02B'), 'not in SHOTS_BOARDS')
      test.skip(w > 600, 'P02b is the phone board')

      /* A REAL ACCOUNT THAT HAS NOT CONFIRMED. The board's whole subject is the screen between
         a person and a side, so an already-confirmed account would shoot the wrong screen. */
      const slug = await ravenSlug(page)
      await page.goto('/plan/')
      await page.evaluate(() => { window.localStorage.clear() })

      await page.goto(`/plan/join/${slug}`)
      await expect(page.getByTestId('join-form-fields')).toBeVisible()

      /* A FIXED ADDRESS THAT THE SEED DOES NOT USE.
         
         Fixed, so the shot is idempotent: this account is never confirmed, because the harness
         never types a code, so a second run signs back in and lands on the same screen.
         
         NOT a seeded one. "dana.ruiz@example.com" is a real seeded player with her own
         password, so signing up as her failed and the shot showed the join page instead. The
         harness said "element not found" and nothing about why. */
      await page.getByLabel('Email').fill('p02b.shot@example.com')
      await page.getByLabel('Password').fill('a-long-enough-password')
      await page.getByLabel('Name *').fill('Dana Ruiz')
      await page.getByLabel('Callsign *').fill('VIPER')
      await page.getByRole('button', { name: 'Continue: confirm my email' }).click()

      /* THE OUTCOMES BLOCK IS THE BOARD. Without it this is the ordinary confirm screen, and a
         shot of that would pass every check here while showing none of P02b. */
      /* SAY WHERE IT WENT. "element not found" does not tell you whether the sign-up failed,
         the join succeeded outright, or the route moved. */
      const landed = page.url()
      const body = (await page.locator('body').innerText()).slice(0, 160).replace(/\s+/g, ' ')
      expect(page.getByTestId('join-outcomes'), `landed on ${landed} showing: ${body}`).toBeVisible()
      await expect(page.getByText('waiting for approval')).toBeVisible()

      await shot(page, 'P02B', w)
    })

    test('P03 P03b P04 join states', async ({ page }) => {
      test.skip(!wanted('P03') && !wanted('P03B') && !wanted('P04'), 'not in SHOTS_BOARDS')
      test.skip(w > 600, 'these three are phone boards')

      /* THE STATES ARE DRIVEN THROUGH THE REAL API, not by a mocked response. A shot of a
         component rendered with made-up props proves the component draws; it does not prove a
         real player in that state ever sees it.
         
         The default account is used because /me needs a CONFIRMED email, as the join itself
         does. An unconfirmed account gets 403 there, the page falls back to the form, and the
         shot would be of the wrong screen. */
      const slug = await ravenSlug(page)
      await page.goto(`/plan/join/${slug}`)

      const state = await page.evaluate(async (s) => {
        const token = window.localStorage.getItem('fc_token')
        const res = await fetch(`/plan/api/join/${s}/me`, {
          headers: { Authorization: `Bearer ${token}` },
        })
        if (!res.ok) return `me failed: ${res.status}`
        return (await res.json()) as { status: string }
      }, slug)
      if (typeof state === 'string') throw new Error(state)

      /* NAME THE STATE IN THE FAILURE. "No card visible" does not say whether the fixture
         changed, the lookup failed, or the card stopped rendering. */
      const card = page.locator('[data-testid^="state-"]')
      await expect(card, `the API says status=${state.status}`).toBeVisible()

      if (wanted('P04')) await shot(page, 'P04', w)
    })

    test('P03 P03b the states a player can be in', async ({ page }) => {
      test.skip(!wanted('P03') && !wanted('P03B') && !wanted('P03W') && !wanted('P03C'), 'not in SHOTS_BOARDS')
      test.skip(w > 600, 'these are phone boards')

      /* EACH STATE IS A REAL ACCOUNT IN THAT REAL STATE, driven through the API. No override
         and no mocked response: a shot of a component rendered with made-up props proves the
         component draws, and proves nothing about whether a player ever gets there.
         
         A new account per state, so the seeded roster the other boards depend on is untouched. */

      /* A FRESH ADDRESS FOR EVERY RUN.
         
         The sign-up form signs in AND joins in one step, so an account that is already confirmed
         joins the moment it submits. Reusing p03.full@... across runs made the "full" visitor a
         member of the side, and the page showed Waitlisted where the shot needed Full. The
         pictures do not show an address, so a new one each run costs nothing. */
      const run = Date.now().toString(36)
      const addr = (label: string) => `p03.${label}.${run}@example.com`

      async function asNewPlayer(label: string, into: string, andJoin = true) {
        await page.goto('/plan/')
        await page.evaluate(() => { window.localStorage.clear() })
        await page.goto(`/plan/join/${into}`)
        await expect(page.getByTestId('join-form-fields')).toBeVisible()
        await page.getByLabel('Email').fill(addr(label))
        await page.getByLabel('Password').fill('a-long-enough-password')
        await page.getByLabel('Name *').fill(`State ${label}`)
        await page.getByLabel('Callsign *').fill(label.toUpperCase())
        await page.getByRole('button', { name: 'Continue: confirm my email' }).click()
        await page.waitForLoadState('networkidle')

        /* CONFIRM THE EMAIL THROUGH THE SAME API CALLS THE CONFIRM PAGE MAKES, then join.
           Driving the six digit boxes in the harness raced the page's own request for a new code.
           Asking for the code, reading it from the development outbox and verifying it is the
           same exchange a player has, and every call is a real one. Nothing fakes a state. */
        const email = addr(label)
        const result = await page.evaluate(async ({ to, side, doJoin }) => {
          const token = window.localStorage.getItem('fc_token')
          const auth = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }
          /* A RE-RUN REUSES THESE ADDRESSES. If this one is already confirmed there is no code to
             find, and asking for one only fails. */
          const state = (await (await fetch('/plan/api/account/email-confirmation', {
            headers: auth,
          })).json()) as { confirmed: boolean }
          if (!state.confirmed) {
            await fetch('/plan/api/account/email-confirmation', { method: 'POST', headers: auth })

            const box = await fetch(`/plan/api/dev/outbox?to=${encodeURIComponent(to)}`)
            const mails = box.ok ? ((await box.json()) as { text: string }[]) : []
            let code: string | null = null
            for (const m of mails) {
              const found = /(\d{3})\s*(\d{3})/.exec(m.text)
              if (found) { code = `${found[1]}${found[2]}`; break }
            }
            if (!code) return 'no confirmation code in the outbox'

            const verify = await fetch('/plan/api/account/email-confirmation/verify', {
              method: 'POST', headers: auth, body: JSON.stringify({ code }),
            })
            if (!verify.ok) return `verify refused: ${verify.status}`
          }

          if (!doJoin) return 'joined'
          const join = await fetch(`/plan/api/join/${side}`, {
            method: 'POST', headers: auth,
            body: JSON.stringify({ name: 'State player', callsign: 'STATE' }),
          })
          return join.ok ? 'joined' : `join refused: ${join.status}`
        }, { to: email, side: into, doJoin: andJoin })
        if (result !== 'joined') throw new Error(`${email}: ${result}`)
      }

      /* A SIDE OF ITS OWN FOR THESE STATES.
      
         Full, closed and the waitlist all need a side at its cap or with a shut link. Driving
         the seeded Raven into those states would change the numbers R01 and E04 are filed
         against, so this makes a side with a cap of one and uses that.
         
         Nothing is faked: the states below are real rows in a real plan, reached the way a
         player reaches them. */
      await signIn(page)
      /* LAND ON THE APP BEFORE ASKING ITS API ANYTHING. signIn resolves when the form submits,
         which can be before the session is stored, so the call below sometimes ran with no
         token and answered 401 for a leader who was signed in. */
      await page.goto('/plan/plans')
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
      const made = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const auth = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }

        const made = await fetch('/plan/api/plans', {
          method: 'POST', headers: auth,
          body: JSON.stringify({
            eventName: 'OP: KESTREL RIDGE', sideName: 'Task Force Kestrel', startsOn: '2099-04-18',
          }),
        })
        if (!made.ok) return { error: `create plan: ${made.status} ${(await made.text()).slice(0, 120)}` }
        const plan = (await made.json()) as { id: string }

        await fetch(`/plan/api/plans/${plan.id}/recruiting/settings`, {
          method: 'PATCH', headers: auth,
          body: JSON.stringify({ cap: 1, waitlistWhenFull: true, approveOffListJoins: true }),
        })
        const link = await fetch(`/plan/api/plans/${plan.id}/recruiting/link`, {
          method: 'POST', headers: auth,
        })
        if (!link.ok) return { error: `open link: ${link.status} ${(await link.text()).slice(0, 120)}` }
        return { id: plan.id, slug: ((await link.json()) as { slug: string | null }).slug }
      })
      if (!made || 'error' in made || !made.slug) {
        throw new Error(`could not make the side these states need: ${JSON.stringify(made)}`)
      }
      const stateSlug = made.slug
      const statePlanId = made.id

      /* SIGN OUT FIRST. A signed-in browser is redirected away from the sign-in page, so signing
         in as the leader while a player session is still stored looked for an email field that
         was never there and timed out. */
      const asLeader = async () => {
        await page.goto('/plan/')
        await page.evaluate(() => { window.localStorage.clear() })
        await signIn(page)
        /* LAND ON THE APP BEFORE ASKING ITS API ANYTHING. Without it the next fetch runs before
           the signed-in page exists and comes back with an empty body, which surfaced as
           "Unexpected end of JSON input" and said nothing about why. */
        await page.goto('/plan/plans')
      }

      const shotState = async (id: string, testId: string) => {
        await page.goto(`/plan/join/${stateSlug}`)
        /* SAY WHAT THE PAGE SHOWED, and what the server said. "No card" does not tell a stale
           fixture from a wrong state from a failed lookup. */
        await page.waitForLoadState('networkidle')
        const seen = await page.evaluate(async (side) => {
          const token = window.localStorage.getItem('fc_token')
          const res = await fetch(`/plan/api/join/${side}/me`, { headers: { Authorization: `Bearer ${token}` } })
          const mine = res.ok ? ((await res.json()) as { status: string; sideIsFull: boolean; linkIsOpen: boolean }) : null
          const cards = [...document.querySelectorAll('[data-testid^="state-"]')].map((e) => e.getAttribute('data-testid'))
          return { api: res.status, mine, cards }
        }, stateSlug)
        await expect(
          page.getByTestId(testId),
          `${id}: wanted ${testId}; the page showed ${JSON.stringify(seen)}`,
        ).toBeVisible()
        await shot(page, id, w)
      }

      /* THE ORDER MATTERS, and each step is the real thing a person or a leader does:
           1. a player joins and WAITS for approval          -> P03 waiting
           2. the leader approves them, taking the one place  -> the side is full
           3. a second player looks at it                     -> P03 full
           4. that player joins a full side                   -> P03b waitlist, with a number
           5. the leader closes the link, a third looks       -> P03 closed */
      await asNewPlayer('waiting', stateSlug)
      if (wanted('P03W')) await shotState('P03W', 'state-waiting')

      /* APPROVE THEM AS THE LEADER, through the endpoint the roster itself uses. */
      await asLeader()
      const approved = await page.evaluate(async (planId) => {
        const token = window.localStorage.getItem('fc_token')
        const auth = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }
        const plans = (await (await fetch('/plan/api/plans', { headers: auth })).json()) as
          { lead: { id: string; sideName: string }[] }
        const mine = plans.lead.find((x) => x.id === planId)
        if (!mine) return `no such side: wanted ${planId.slice(0, 8)}, the leader has ${plans.lead.map((x) => x.id.slice(0, 8)).join(',')}`
        const roster = (await (await fetch(`/plan/api/plans/${mine.id}/roster?tab=waitingApproval`, {
          headers: auth,
        })).json()) as { players: { id: string }[] }
        const row = roster.players[0]
        if (!row) return 'nobody is waiting'
        const res = await fetch(`/plan/api/plans/${mine.id}/recruiting/approvals/${row.id}`, {
          method: 'POST', headers: auth,
        })
        return res.ok ? 'approved' : `approve refused: ${res.status}`
      }, statePlanId)
      if (approved !== 'approved') throw new Error(`could not fill the side: ${approved}`)

      await asNewPlayer('full', stateSlug, false)
      if (wanted('P03')) await shotState('P03', 'state-full')

      /* THE SAME PLAYER JOINS A FULL SIDE and lands on the waitlist. */
      await page.evaluate(async (side) => {
        const token = window.localStorage.getItem('fc_token')
        await fetch(`/plan/api/join/${side}`, {
          method: 'POST',
          headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
          body: JSON.stringify({ name: 'Queue player', callsign: 'QUEUE' }),
        })
      }, stateSlug)
      if (wanted('P03B')) await shotState('P03B', 'state-waitlisted')

      /* THE LINK CLOSES, and somebody who has not joined looks.
         The account is made BEFORE the link closes. A closed link hides the sign-up form, so
         creating it afterwards looked for fields that were never there. The player then signs
         back in, which is what somebody returning to a dead link does. */
      await asNewPlayer('closed', stateSlug, false)
      await asLeader()
      await page.evaluate(async (planId) => {
        const token = window.localStorage.getItem('fc_token')
        const auth = { Authorization: `Bearer ${token}` }
        const plans = (await (await fetch('/plan/api/plans', { headers: auth })).json()) as
          { lead: { id: string; sideName: string }[] }
        const mine = plans.lead.find((x) => x.id === planId)
        if (mine) {
          await fetch(`/plan/api/plans/${mine.id}/recruiting/link`, { method: 'DELETE', headers: auth })
        }
      }, statePlanId)
      await page.goto('/plan/')
      await page.evaluate(() => { window.localStorage.clear() })
      await signIn(page, addr('closed'), 'a-long-enough-password')
      if (wanted('P03C')) await shotState('P03C', 'state-closed')
    })

    test('C04 Raven is ready', async ({ page }) => {
      test.skip(!wanted('C04'), 'not in SHOTS_BOARDS')
      await signIn(page)
      /* LAND ON THE APP BEFORE ASKING ITS API ANYTHING: signIn resolves before the session is
         stored, and a call made too early answers 401 for somebody who is signed in. */
      await page.goto('/plan/plans')
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible()

      const planId = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
        const body = (await res.json()) as { lead: { id: string; sideName: string }[] }
        return body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? null
      })
      if (!planId) throw new Error('this account leads no Raven side, so there is no C04 to shoot')

      /* A LEADER ARRIVES AT C04 WITH A LIVE LINK AND AN IMPORT BEHIND THEM. A freshly seeded Raven has
         neither, so the link card is absent and the claim row has nothing to count. Open the link
         and paste the names the way C03b does, each only if it is not already there, so a second
         run changes nothing. */
      const prepared = await page.evaluate(async (id) => {
        const token = window.localStorage.getItem('fc_token')
        const auth = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }
        const link = await fetch(`/plan/api/plans/${id}/recruiting/link`, { method: 'POST', headers: auth })
        if (!link.ok) return `open link: ${link.status}`
        const seen = (await (await fetch(`/plan/api/plans/${id}/recruiting/places`, { headers: auth })).json()) as
          { places: { name: string; status: string }[] }
        const open = new Set(seen.places.filter((x) => x.status.toLowerCase() === 'open').map((x) => x.name.trim().toLowerCase()))
        const text = 'Omar Haddad\nTom Reed\nSam Patel\nRae Lin'
        if (text.split('\n').every((n) => open.has(n.trim().toLowerCase()))) return 'ready'
        const pre = await fetch(`/plan/api/plans/${id}/import/preview-text`, {
          method: 'POST', headers: auth, body: JSON.stringify({ text }),
        })
        if (!pre.ok) return `preview: ${pre.status}`
        const done = await fetch(`/plan/api/plans/${id}/import/commit`, {
          method: 'POST', headers: auth, body: JSON.stringify(await pre.json()),
        })
        return done.ok ? 'ready' : `commit: ${done.status}`
      }, planId)
      if (prepared !== 'ready') throw new Error(`could not prepare Raven for C04: ${prepared}`)

      await page.goto(`/plan/plans/${planId}/ready`)
      await expect(page.getByTestId('ready')).toBeVisible()

      /* COUNT WHAT IS ON IT. The heading renders before the counts do, so a shot taken early
         would show "0 on Raven" and look like a fault in the page. */
      await expect(page.getByTestId('ready-link')).toBeVisible()
      await expect(page.getByTestId('ready-next')).toBeVisible()
      const summary = await page.getByTestId('ready-summary').innerText()
      expect(summary, `the summary should carry real counts, not zeros: ${summary}`).not.toMatch(/^0 on/)

      await shot(page, 'C04', w)
    })

    /* K00, the field page (#1087). A FRESH account owns the field, as on O02: the events here are
     * plans, and making them as BARON would put three more plans on O01. BARON joins as staff.
     * Each event is a new plan, so it is a draft; the board's "sign-up open" and "ended" need a
     * side that recruited and played. */
    test('K00 field page', async ({ page }) => {
      test.skip(!wanted('K00'), 'not in SHOTS_BOARDS')
      const email = `dee.marsh${w}.${Date.now() % 100000}@example.com`
      await signIn(page, email, 'field-owner-password')
      await expect(page.getByRole('heading', { name: 'Account made' })).toBeVisible()
      await page.getByLabel('Name').fill('Dee Marsh')
      await page.getByRole('button', { name: 'Continue' }).click()
      await expect(page).not.toHaveURL(/welcome/)
      const fieldId = await page.evaluate(async (staffEmail) => {
        const token = window.localStorage.getItem('fc_token')
        const h = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }
        const ok = async (r: Promise<Response>, what: string) => {
          const x = await r
          if (!x.ok) throw new Error(`${what}: ${x.status} ${await x.text()}`)
          return x
        }
        const field = (await (await ok(fetch('/plan/api/fields', { method: 'POST', headers: h, body: JSON.stringify({ name: 'Cedar Hill Airsoft', location: 'Bastrop, TX' }) }), 'field')).json()) as { id: string }
        await ok(fetch(`/plan/api/fields/${field.id}`, {
          method: 'PUT', headers: h,
          body: JSON.stringify({ name: 'Cedar Hill Airsoft', location: 'Bastrop, TX', fpsLimits: 'AEG 400 · DMR 450, 30 m', eyeProtection: 'Full seal, ANSI Z87.1+', waiverUrl: 'cedarhill.example/waiver' }),
        }), 'rules')
        await ok(fetch(`/plan/api/fields/${field.id}/staff`, { method: 'POST', headers: h, body: JSON.stringify({ email: staffEmail }) }), 'staff')
        let first = ''
        for (const [name, day] of [['Winter Op 2025', '2025-01-18'], ['Winter Op 2026', '2026-01-17'], ['Winter Op 2027', '2027-01-16']]) {
          const plan = (await (await ok(fetch('/plan/api/plans', {
            method: 'POST', headers: h,
            body: JSON.stringify({ eventName: name, startsOn: day, sideName: 'BLUFOR', cap: 120, fieldId: field.id }),
          }), name)).json()) as { id: string }
          if (!first) first = plan.id
        }
        // A six-point AO, as K00 draws, kept from the first event as the field map.
        const ring = [[-97.8, 30.25], [-97.79, 30.249], [-97.782, 30.253], [-97.783, 30.262], [-97.792, 30.265], [-97.801, 30.259], [-97.8, 30.25]]
        await ok(fetch(`/plan/api/plans/${first}/map/boundary`, { method: 'PUT', headers: h, body: JSON.stringify({ type: 'Polygon', coordinates: [ring] }) }), 'boundary')
        await ok(fetch(`/plan/api/fields/${field.id}/map`, { method: 'PUT', headers: h, body: JSON.stringify({ planId: first }) }), 'map')
        return field.id
      }, BARON.email)
      await page.goto(`/plan/fields/${fieldId}`)
      await expect(page.getByTestId('field-page')).toBeVisible()
      await expect(page.getByText('AO, 6 points, Satellite · reused by every event here')).toBeVisible()
      await expect(page.getByTestId('field-events')).toContainText('Winter Op 2027')
      await expect(page.getByTestId('field-staff')).toContainText('Staff · can run events')
      await page.waitForTimeout(1500)
      await shot(page, 'K00', w)
    })

    /* K01, copy last year's event (#1088). A fresh account, as for K00. Last year's Winter Op is made
     * the way a field's first year is (the template), then given its caps and its players. */
    test('K01 copy last year', async ({ page }) => {
      test.skip(!wanted('K01'), 'not in SHOTS_BOARDS')
      const email = `dee.k01.${w}.${Date.now() % 100000}@example.com`
      await signIn(page, email, 'field-owner-password')
      await expect(page.getByRole('heading', { name: 'Account made' })).toBeVisible()
      await page.getByLabel('Name').fill('Dee Marsh')
      await page.getByRole('button', { name: 'Continue' }).click()
      await expect(page).not.toHaveURL(/welcome/)
      const fieldId = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const h = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }
        const ok = async (r: Promise<Response>, what: string) => {
          const x = await r
          if (!x.ok) throw new Error(`${what}: ${x.status} ${await x.text()}`)
          return x
        }
        const field = (await (await ok(fetch('/plan/api/fields', { method: 'POST', headers: h, body: JSON.stringify({ name: 'Cedar Hill Airsoft', location: 'Bastrop, TX' }) }), 'field')).json()) as { id: string }
        await ok(fetch(`/plan/api/fields/${field.id}`, {
          method: 'PUT', headers: h,
          body: JSON.stringify({ name: 'Cedar Hill Airsoft', location: 'Bastrop, TX', fpsLimits: 'AEG 400 · DMR 450, 30 m', eyeProtection: 'Full seal, ANSI Z87.1+', waiverUrl: 'cedarhill.example/waiver' }),
        }), 'rules')
        const made = (await (await ok(fetch(`/plan/api/fields/${field.id}/events`, {
          method: 'POST', headers: h,
          body: JSON.stringify({ name: 'Cedar Hill Winter Op', startsOn: '2026-01-17', startsAtTime: '10:00', endsAtTime: '15:00', timeZone: 'America/Chicago' }),
        }), 'last year')).json()) as { planIds: string[] }
        const ring = [[-97.8, 30.25], [-97.79, 30.249], [-97.782, 30.253], [-97.783, 30.262], [-97.792, 30.265], [-97.801, 30.259], [-97.8, 30.25]]
        await ok(fetch(`/plan/api/plans/${made.planIds[0]}/map/boundary`, { method: 'PUT', headers: h, body: JSON.stringify({ type: 'Polygon', coordinates: [ring] }) }), 'boundary')
        await ok(fetch(`/plan/api/fields/${field.id}/map`, { method: 'PUT', headers: h, body: JSON.stringify({ planId: made.planIds[0] }) }), 'map')
        // 60 places a side, and last year's 104 players: 52 a side, from a ticket export pasted in.
        for (const [i, id] of made.planIds.entries()) {
          const plan = await (await ok(fetch(`/plan/api/plans/${id}`, { headers: h }), 'plan')).json()
          await ok(fetch(`/plan/api/plans/${id}`, { method: 'PUT', headers: h, body: JSON.stringify({ ...plan, cap: 60 }) }), 'cap')
          const text = ['Name,Email', ...Array.from({ length: 52 }, (_, n) => `Player ${i}-${n},p${i}x${n}.${Date.now() % 100000}@example.com`)].join('\n')
          const pre = await ok(fetch(`/plan/api/plans/${id}/import/preview-text`, { method: 'POST', headers: h, body: JSON.stringify({ text }) }), 'preview')
          await ok(fetch(`/plan/api/plans/${id}/import/commit`, { method: 'POST', headers: h, body: JSON.stringify(await pre.json()) }), 'commit')
        }
        return field.id
      })
      await page.goto(`/plan/fields/${fieldId}/new-event`)
      await expect(page.getByRole('heading', { name: 'New event at Cedar Hill Airsoft' })).toBeVisible()
      await expect(page.getByTestId('kept')).toContainText('BLUFOR and OPFOR, 60 places each')
      await expect(page.getByText("Email last year's 104 players when you publish sign-up")).toBeVisible()
      await expect(page.getByRole('button', { name: 'Create Cedar Hill Winter Op 2027' })).toBeVisible()
      await page.waitForTimeout(800)
      await shot(page, 'K01', w)
    })

    /* K02, the event page (#1089). Winter Op 2026 had 18 walk-ups; Winter Op 2027 is copied from it and
     * has 96 sign-ups on BLUFOR, with 4 pairs of friends who named each other. The shot is taken after
     * "Auto-balance", so the sides are 48 and 48 in squads of eight. */
    test('K02 event page', async ({ page }) => {
      test.skip(!wanted('K02'), 'not in SHOTS_BOARDS')
      const email = `dee.k02.${w}.${Date.now() % 100000}@example.com`
      await signIn(page, email, 'field-owner-password')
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
        const last = (await (await ok(fetch(`/plan/api/fields/${field.id}/events`, {
          method: 'POST', headers: h,
          body: JSON.stringify({ name: 'Winter Op 2026', startsOn: '2026-01-17', startsAtTime: '10:00', endsAtTime: '15:00', timeZone: 'America/Chicago' }),
        }), 'last year')).json()) as { id: string; planIds: string[] }
        const ring = [[-97.8, 30.25], [-97.79, 30.249], [-97.782, 30.253], [-97.783, 30.262], [-97.792, 30.265], [-97.801, 30.259], [-97.8, 30.25]]
        await ok(fetch(`/plan/api/plans/${last.planIds[0]}/map/boundary`, { method: 'PUT', headers: h, body: JSON.stringify({ type: 'Polygon', coordinates: [ring] }) }), 'boundary')
        await ok(fetch(`/plan/api/fields/${field.id}/map`, { method: 'PUT', headers: h, body: JSON.stringify({ planId: last.planIds[0] }) }), 'map')
        for (const id of last.planIds) {
          const plan = await (await ok(fetch(`/plan/api/plans/${id}`, { headers: h }), 'plan')).json()
          await ok(fetch(`/plan/api/plans/${id}`, { method: 'PUT', headers: h, body: JSON.stringify({ ...plan, cap: 60 }) }), 'cap')
        }
        for (let n = 0; n < 18; n++)
          await ok(fetch(`/plan/api/field-events/${last.id}/walk-ups`, { method: 'POST', headers: h, body: JSON.stringify({ name: `Walk-up ${n}`, callsign: `WU${n}` }) }), 'walk-up')
        const now = (await (await ok(fetch(`/plan/api/fields/${field.id}/events`, {
          method: 'POST', headers: h, body: JSON.stringify({ copyFrom: last.id, startsOn: '2027-01-16', emailPastPlayers: true }),
        }), 'copy')).json()) as { id: string; planIds: string[] }
        const stamp = Date.now() % 100000
        const callsigns = ['VIPER', 'KITE', 'MAKO', 'RAZOR', 'ONYX', 'SABLE', 'TALON', 'EMBER', 'HAWK', 'BISON', 'COBRA', 'DUSK']
        const rows = ['name,email,callsign,play with', ...Array.from({ length: 96 }, (_, n) => {
          const cs = `${callsigns[n % 12]}${Math.floor(n / 12) + 1}`
          const friend = n < 8 && n % 2 === 0 ? `${callsigns[(n + 1) % 12]}1` : ''
          return `Player ${n + 1},k02.${n}.${stamp}@example.com,${cs},${friend}`
        })]
        const form = new FormData()
        form.append('file', new Blob([rows.join('\n')], { type: 'text/csv' }), 'signups.csv')
        await ok(fetch(`/plan/api/plans/${now.planIds[0]}/roster/commit`, { method: 'POST', headers: { Authorization: `Bearer ${token}` }, body: form }), 'sign-ups')
        return { fieldId: field.id, eventId: now.id }
      })
      await page.goto(`/plan/fields/${made.fieldId}/events/${made.eventId}`)
      await expect(page.getByRole('heading', { name: 'Winter Op 2027' })).toBeVisible()
      await page.getByRole('button', { name: 'Auto-balance' }).click()
      await expect(page.getByTestId('friends-line')).toContainText('4 pairs moved to keep them together.')
      await expect(page.getByTestId('event-sides')).toContainText('OPFOR · 48 players')
      await page.waitForTimeout(800)
      await shot(page, 'K02', w)
    })

    /* K03, the sign-up page (#1090). Winter Op 2027 at Cedar Hill, with the field's rules and waiver link, 60
     * places a side and 48 taken on each, published by the organizer. Shot signed out: that is who opens it. */
    test('K03 sign-up page', async ({ page }) => {
      test.skip(!wanted('K03'), 'not in SHOTS_BOARDS')
      const email = `dee.k03.${w}.${Date.now() % 100000}@example.com`
      await signIn(page, email, 'field-owner-password')
      await expect(page.getByRole('heading', { name: 'Account made' })).toBeVisible()
      await page.getByLabel('Name').fill('Dee Marsh')
      await page.getByRole('button', { name: 'Continue' }).click()
      await expect(page).not.toHaveURL(/welcome/)
      const eventId = await page.evaluate(async () => {
        const token = window.localStorage.getItem('fc_token')
        const h = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }
        const ok = async (r: Promise<Response>, what: string) => {
          const x = await r
          if (!x.ok) throw new Error(`${what}: ${x.status} ${await x.text()}`)
          return x
        }
        const field = (await (await ok(fetch('/plan/api/fields', { method: 'POST', headers: h, body: JSON.stringify({ name: 'Cedar Hill Airsoft', location: 'Bastrop, TX' }) }), 'field')).json()) as { id: string }
        await ok(fetch(`/plan/api/fields/${field.id}`, {
          method: 'PUT', headers: h,
          body: JSON.stringify({
            name: 'Cedar Hill Airsoft', location: 'Bastrop, TX', waiverUrl: 'https://cedarhill.example/waiver',
            eyeProtection: 'Full-seal eye protection (ANSI Z87.1+)', fpsLimits: 'AEG max 400 FPS (0.20 g); DMR 450 FPS with 30 m minimum distance',
          }),
        }), 'rules')
        const ev = (await (await ok(fetch(`/plan/api/fields/${field.id}/events`, {
          method: 'POST', headers: h,
          body: JSON.stringify({ name: 'Winter Op 2027', startsOn: '2027-01-16', startsAtTime: '10:00', endsAtTime: '15:00', timeZone: 'America/Chicago' }),
        }), 'event')).json()) as { id: string; planIds: string[] }
        for (const id of ev.planIds) {
          const plan = await (await ok(fetch(`/plan/api/plans/${id}`, { headers: h }), 'plan')).json()
          await ok(fetch(`/plan/api/plans/${id}`, { method: 'PUT', headers: h, body: JSON.stringify({ ...plan, cap: 60 }) }), 'cap')
        }
        const stamp = Date.now() % 100000
        const rows = ['name,email,callsign', ...Array.from({ length: 96 }, (_, n) => `Player ${n + 1},k03.${n}.${stamp}@example.com,P${n}X${stamp}`)]
        const form = new FormData()
        form.append('file', new Blob([rows.join('\n')], { type: 'text/csv' }), 'signups.csv')
        await ok(fetch(`/plan/api/plans/${ev.planIds[0]}/roster/commit`, { method: 'POST', headers: { Authorization: `Bearer ${token}` }, body: form }), 'sign-ups')
        await ok(fetch(`/plan/api/field-events/${ev.id}/balance`, { method: 'POST', headers: h }), 'balance')
        await ok(fetch(`/plan/api/field-events/${ev.id}/publish-sign-up`, { method: 'POST', headers: h }), 'publish')
        return ev.id
      })
      await page.evaluate(() => { window.localStorage.clear() })
      await page.goto(`/plan/events/${eventId}/sign-up`)
      await expect(page.getByRole('heading', { name: 'Winter Op 2027' })).toBeVisible()
      await expect(page.getByTestId('places')).toContainText('48 of 60 taken')
      await page.waitForTimeout(500)
      await shot(page, 'K03', w)
    })
  })
}
