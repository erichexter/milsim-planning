import { expect, test, type Page } from '@playwright/test'

// Screenshots of every M0 screen at 1440 and 390 wide, for the PR and the board comparison.
// Only runs with SCREENSHOTS_DIR set:  SCREENSHOTS_DIR=../design/2026-12/m0-screens pnpm exec playwright test e2e/screens.spec.ts
const DIR = process.env.SCREENSHOTS_DIR
test.skip(!DIR, 'set SCREENSHOTS_DIR to take screenshots')

const BARON = { email: 'ctan@example.com', password: 'raven-baron-2026' }
const WIDTHS = [
  { w: 1440, h: 900, tag: 'desktop-1440' },
  { w: 390, h: 844, tag: 'mobile-390' },
]

async function shot(page: Page, name: string, tag: string) {
  await page.waitForTimeout(250)
  await page.screenshot({ path: `${DIR}/${name}-${tag}.png`, fullPage: true })
}

async function signIn(page: Page, email = BARON.email, password = BARON.password) {
  await page.goto('/plan/sign-in')
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Continue' }).click()
}

for (const { w, h, tag } of WIDTHS) {
  test.describe(`${tag}`, () => {
    test.use({ viewport: { width: w, height: h } })

    /* The DS2 gallery, which is what #976 asks the harness to shoot: every control the shell has,
     * in every variant, at both widths, next to the board PNGs in the PR.
     *
     * It is first in the file on purpose. It needs no account, so when sign-in is broken this is
     * still the one screenshot that comes out -- and a token or contrast regression is exactly the
     * kind of fault that breaks sign-in and the gallery together. */
    test('DS2 component gallery', async ({ page }) => {
      await page.goto('/plan/gallery')
      await expect(page.getByTestId('gallery')).toBeVisible()
      await expect(page.getByRole('heading', { name: 'DS2 components' })).toBeVisible()
      await shot(page, 'ds2-gallery', tag)
    })

    test('A01/A03 sign in', async ({ page }) => {
      await page.goto('/plan/sign-in')
      await expect(page.getByRole('heading', { name: 'Sign in to BLUFOR' })).toBeVisible()
      await shot(page, 'a01-sign-in-or-create-account', tag)
    })

    test('A04 wrong password', async ({ page }) => {
      await signIn(page, BARON.email, 'not-the-password')
      await expect(page.getByText(/That password does not match/)).toBeVisible()
      await shot(page, 'a04-sign-in-wrong-password', tag)
    })

    test('A04 session expired', async ({ page }) => {
      await page.goto('/plan/sign-in')
      await page.evaluate(() => localStorage.setItem('blufor_last_email', 'dana.ruiz@example.com'))
      await page.goto('/plan/plans')
      await expect(page.getByText('Your session expired. Sign in again.')).toBeVisible()
      await shot(page, 'a04-sign-in-session-expired', tag)
    })

    test('A04 no connection', async ({ page }) => {
      await page.route('**/airsoft-api/auth/enter', (r) => r.abort('internetdisconnected'))
      await signIn(page, 'dana.ruiz@example.com', 'whatever-password')
      await expect(page.getByText(/could not be reached/)).toBeVisible()
      await shot(page, 'a04-sign-in-no-connection', tag)
    })

    test('A02 account made, then confirm the email', async ({ page }) => {
      const email = `jordan.fry${w}.${Date.now() % 100000}@example.com`
      await signIn(page, email, 'jordan-fry-password')
      await expect(page.getByRole('heading', { name: 'Account made' })).toBeVisible()
      await expect(page.getByText(`New account for ${email}.`)).toBeVisible()
      await page.getByLabel('Name').fill('Jordan Fry')
      await shot(page, 'a02-new-account-name', tag)
      await page.getByRole('button', { name: 'Continue' }).click()
      await expect(page.getByRole('heading', { name: 'Check your email' })).toBeVisible()
      await page.getByLabel('Digit 1').click()
      await page.keyboard.insertText('481')
      await shot(page, 'q18-confirm-your-email-code', tag)
    })

    test('O04 loading and O05 could not load', async ({ page }) => {
      await signIn(page)
      await expect(page.getByText('Sides I lead')).toBeVisible()
      await shot(page, 'o01-my-plans-m0-list', tag)

      await page.route('**/plan/api/plans', () => new Promise(() => {}))
      await page.reload()
      await expect(page.getByLabel('Loading your plans')).toBeVisible()
      await page.waitForTimeout(3200)
      await shot(page, 'o04-my-plans-loading', tag)

      await page.unroute('**/plan/api/plans')
      await page.route('**/plan/api/plans', (r) =>
        r.fulfill({ status: 500, contentType: 'application/json', body: JSON.stringify({ error: 'x', reason: 'serverError', errorId: '7f3a-91c2' }) }),
      )
      await page.reload()
      await expect(page.getByRole('heading', { name: 'Your plans did not load' })).toBeVisible({ timeout: 8000 })
      await shot(page, 'o05-my-plans-could-not-load', tag)
    })

    test('S01 account and X01 offline + leave dialog', async ({ page, context }) => {
      await signIn(page)
      await expect(page.getByText('Sides I lead')).toBeVisible()
      await page.goto('/plan/settings/account')
      await expect(page.getByRole('heading', { name: 'Account', exact: true })).toBeVisible()
      await shot(page, 's01-account-settings', tag)

      await page.getByLabel('Name').fill('Chris "BARON" Tan')
      await context.setOffline(true)
      await expect(page.getByText(/You are offline/)).toBeVisible()
      await shot(page, 'x01-offline-banner-unsaved', tag)
      await page.evaluate(() => window.scrollTo(0, 0))
      if (w > 600) await page.getByRole('link', { name: 'My plans' }).click()
      else await page.getByRole('link', { name: 'BLUFOR Planning home' }).click()
      await expect(page.getByText('Leave without saving?')).toBeVisible()
      await shot(page, 'x01-leave-without-saving', tag)
      await context.setOffline(false)
    })

    test('Help and reset password', async ({ page }) => {
      await page.goto('/plan/reset-password?email=ctan@example.com')
      await expect(page.getByRole('heading', { name: 'Reset your password' })).toBeVisible()
      await shot(page, 'a01-reset-password', tag)
      await signIn(page)
      await expect(page.getByText('Sides I lead')).toBeVisible()
      await page.goto('/plan/help')
      await shot(page, 'help', tag)
      if (w > 600) {
        await page.getByRole('button', { name: 'Account menu' }).click()
        await shot(page, 'app-shell-account-menu', tag)
      } else {
        await page.getByRole('button', { name: /Planning/ }).click()
        await shot(page, 'app-shell-product-switcher', tag)
      }
    })
  })
}
