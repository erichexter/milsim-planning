import { expect, test, type Page } from '@playwright/test'
import { fileURLToPath } from 'node:url'
import { BARON } from './fixture'

/* THE IMPORT SCREENS AGAINST THE REAL STACK (#1001).
 *
 * Every fixture in e2e/fixtures goes through the real routes: the browser uploads or pastes, the
 * API parses it, and the counts on the screen are the ones the engine produced. A unit test with a
 * hand-written preview cannot catch a wire shape that changed, and that is the fault these three
 * specs exist for.
 *
 * NOTHING HERE COMMITS. Preview writes nothing, so these specs leave the dev database as they
 * found it and can be run again and again.
 */

const TICKETS = fileURLToPath(new URL('./fixtures/kestrel-ridge-tickets.csv', import.meta.url))
const SIGNUPS = fileURLToPath(new URL('./fixtures/raven-signups-dec3.csv', import.meta.url))

const GOING = [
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

async function signIn(page: Page) {
  await page.goto('/plan/sign-in')
  await page.getByLabel('Email').fill(BARON.email)
  await page.getByLabel('Password', { exact: true }).fill(BARON.password)
  await page.getByRole('button', { name: 'Continue' }).click()
  /* Wait until the sign-in has stored the token. Without this the next page.goto aborts the in-flight
   * POST /auth/enter (ERR_ABORTED in the CI trace for #1197), the page has no session and lands back on
   * the sign-in form, and "My plans" never shows. It is a race in the test, not in the app. */
  await page.waitForFunction(() => !!window.localStorage.getItem('fc_token'))
}

/** Task Force Raven's id, asked of the API rather than hard-coded: a stale id shoots an error page. */
async function ravenId(page: Page): Promise<string> {
  await page.goto('/plan/plans')
  await expect(page.getByRole('heading', { name: 'My plans' })).toBeVisible()
  const id = await page.evaluate(async () => {
    const token = window.localStorage.getItem('fc_token')
    const res = await fetch('/plan/api/plans', { headers: { Authorization: `Bearer ${token}` } })
    const body = (await res.json()) as { lead: { id: string; sideName: string; eventName: string }[] }
    /* KESTREL RIDGE, the side with the seeded roster on it. Two plans carry the Raven side name,
     * and the other one is empty: importing into it shows every row as new and no updates at all,
     * which is a different screen from the board. */
    return body.lead.find((x) => x.eventName.includes('KESTREL RIDGE'))?.id
      ?? body.lead.find((x) => x.sideName.includes('Raven'))?.id ?? body.lead[0]?.id ?? null
  })
  if (!id) throw new Error('this account leads no side, so there is nothing to import into')
  return id
}

test('a ticket export is read, filtered to our side, and counted', async ({ page }) => {
  await signIn(page)
  const planId = await ravenId(page)
  await page.goto(`/plan/plans/${planId}/people`)

  await expect(page.getByTestId('plan-step-people')).toBeVisible()
  await page.getByLabel('Ticket export file').setInputFiles(TICKETS)

  const banner = page.getByTestId('side-filter')
  await expect(banner).toContainText('164 of 300 rows')

  const counts = page.getByTestId('people-counts')
  await expect(counts).toContainText('164 Raven rows')
  await expect(counts).toContainText('147 with their own email')
  await expect(counts).toContainText('17 with no attendee email become places to claim')

  /* ONE ORDER, THREE PLAYERS. The buyer's address is on all three rows, so matching on it would
   * collapse them into one person and two players would vanish without a word. */
  const buyer = page.getByTestId('buyer-example')
  await expect(buyer).toContainText('One buyer, 3 tickets → 3 players')

  // The card column is read and thrown away; its values never reach the browser.
  await expect(page.getByTestId('columns-matched')).toContainText('Ignored, never stored')
  expect(await page.content()).not.toContain('4242')
})

test('a Facebook Going list becomes names, with the junk lines dropped', async ({ page }) => {
  await signIn(page)
  const planId = await ravenId(page)
  await page.goto(`/plan/plans/${planId}/people`)

  await expect(page.getByTestId('plan-step-people')).toBeVisible()
  await page.getByTestId('source-paste').click()
  await page.getByLabel(/Going/).fill(GOING)

  const kept = page.getByTestId('kept-names')
  await expect(kept).toContainText('Dana Ruiz')
  await expect(kept).toContainText('Sam Patel')
  await expect(kept).toContainText('Rae Lin')
  // "Going" and "Add friend" are lines in the paste, not people.
  await expect(kept).not.toContainText('Add friend')

  await expect(page.getByTestId('people-counts')).toContainText('places on Raven, one per name')
})

test('a sign-up sheet is matched column by column, then checked row by row', async ({ page }) => {
  await signIn(page)
  const planId = await ravenId(page)
  await page.goto(`/plan/plans/${planId}/roster/import`)

  await expect(page.getByTestId('roster-import')).toBeVisible()
  await page.getByLabel('Roster file').setInputFiles(SIGNUPS)

  const rows = page.getByTestId('column-rows').locator('tr')
  await expect(rows).toHaveCount(7)
  await expect(page.getByLabel('Roster field for full_name')).toHaveValue('Name')
  await expect(page.getByLabel('Roster field for email')).toHaveValue('Email')
  await expect(page.getByLabel('Roster field for callsign')).toHaveValue('Callsign')
  await expect(page.getByLabel('Roster field for facebook_name')).toHaveValue('DiscordName')

  await page.getByRole('button', { name: /^Check 40 rows$/ }).click()

  const counts = page.getByTestId('check-counts')
  await expect(counts).toContainText('new players')

  /* NO ROW NUMBER MAY EXCEED THE FILE. "row 207 of 176" is the fault this screen was asked to end,
   * so every number in the table is checked, not a chosen one.
   *
   * The LAST LINE is 41, not 40: the sheet has 40 player rows under a header, and the number the
   * leader is shown is the line in their own file. Checking against 40 would call a correct number
   * a bug. */
  const lastLine = 41
  let seen = 0
  for (const tab of ['callsigns', 'errors', 'updates', 'new']) {
    await page.getByTestId(`check-tab-${tab}`).click()
    const cells = await page.getByTestId('check-rows').locator('td:first-child').allInnerTexts()
    for (const cell of cells) {
      const n = Number(cell)
      expect(Number.isInteger(n) && n >= 1 && n <= lastLine).toBe(true)
      seen++
    }
  }
  // An empty table passes the loop above without reading a single number.
  expect(seen).toBeGreaterThan(30)

  // The box is unticked, and this spec never presses the button that would import anything.
  await expect(page.getByTestId('email-now').getByRole('checkbox')).not.toBeChecked()
})
