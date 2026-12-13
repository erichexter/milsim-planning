import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { clearSession, saveTokens } from '@/lib/session'
import { resetStoreLinks } from '@/lib/storeLinks'

/*
 * #1385: P04 "Get BLUFOR Tracking" with the App Store and Google Play links. The links come from the server
 * (GET /plan/api/store-links); the page never makes one up. No links, or a link that is not https: no card.
 */
const SLUG = 'raven-kestrel-ridge'
const APPLE = 'https://apps.apple.com/app/blufor-tracking/id000'
const PLAY = 'https://play.google.com/store/apps/details?id=example.blufor'
const VIEW = {
  sideName: 'Task Force Raven', eventName: 'OP: KESTREL RIDGE', startsOn: '2099-04-18', endsOn: '2099-04-19',
  isOpen: true, placesLeft: 36, waitlistWhenFull: true, shortName: 'Raven', invitedBy: 'BARON', about: null,
  fieldName: null, ticketUrl: null, cap: 200, taken: 164, closesAt: null, approveOffListJoins: true,
}
const MINE = {
  planId: 'p1', sideName: 'Task Force Raven', shortName: 'Raven', eventName: 'OP: KESTREL RIDGE',
  status: 'OnTheSide', linkIsOpen: true, linkClosedAt: null, sideIsFull: false,
  waitlistWhenFull: true, waitlistPosition: null, offerExpiresAt: null, callsign: 'VIPER', sentToTracking: false,
}
const LINKS = { appStore: APPLE, playStore: PLAY }

beforeEach(() => {
  vi.restoreAllMocks()
  resetStoreLinks()
  clearSession()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

function joinPage(mine: object, links: object | null) {
  const asked: string[] = []
  vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({
    'GET /plan/api/account': () => json(ACCOUNT),
    [`GET /plan/api/join/${SLUG}`]: () => json(VIEW),
    [`GET /plan/api/join/${SLUG}/me`]: () => json(mine),
    'GET /plan/api/store-links': () => {
      asked.push('yes')
      return links ? json(links) : new Response(null, { status: 500 })
    },
  }))
  renderAt(`/join/${SLUG}`)
  return asked
}

describe('P04: a player on the side gets the app links (#1385)', () => {
  it('shows "Get BLUFOR Tracking" with the two links the server gives, and the way to their page', async () => {
    joinPage(MINE, LINKS)
    await screen.findByTestId('state-joined')
    const card = await screen.findByTestId('get-tracking')
    expect(card).toHaveTextContent('Get BLUFOR Tracking')
    expect(card).toHaveTextContent('Your squad shows up there when BARON sends Raven.')
    expect(within(card).getByRole('link', { name: 'App Store' })).toHaveAttribute('href', APPLE)
    expect(within(card).getByRole('link', { name: 'Google Play' })).toHaveAttribute('href', PLAY)
    expect(screen.getByTestId('open-my-page')).toHaveAttribute('href', expect.stringMatching(/\/plans\/p1\/home$/))
  })

  it('says the squad is there now once the side is sent', async () => {
    joinPage({ ...MINE, sentToTracking: true }, LINKS)
    expect(await screen.findByTestId('get-tracking')).toHaveTextContent('Your squad is there now.')
  })

  it('shows no card, not a broken link, when the server has no links', async () => {
    const asked = joinPage(MINE, { appStore: null, playStore: null })
    await screen.findByTestId('state-joined')
    await waitFor(() => { expect(asked).toHaveLength(1) })
    expect(screen.queryByTestId('get-tracking')).not.toBeInTheDocument()
    expect(document.querySelector('a[href=""], a:not([href])')).toBeNull()
  })

  it('shows no card when one link is not https', async () => {
    const asked = joinPage(MINE, { appStore: 'http://apps.example/x', playStore: PLAY })
    await screen.findByTestId('state-joined')
    await waitFor(() => { expect(asked).toHaveLength(1) })
    expect(screen.queryByTestId('get-tracking')).not.toBeInTheDocument()
  })

  it('shows no card to somebody waiting for approval: they are not on the side yet', async () => {
    joinPage({ ...MINE, status: 'WaitingForApproval' }, LINKS)
    await screen.findByTestId('state-waiting')
    expect(screen.queryByTestId('get-tracking')).not.toBeInTheDocument()
    expect(screen.queryByTestId('open-my-page')).not.toBeInTheDocument()
  })
})

describe('P02b → P04: Continue after the code opens the join page, not My plans (#1385)', () => {
  it('lands on P04 with the app links', async () => {
    let confirmed = false
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({
      'GET /plan/api/account': () => json({ ...ACCOUNT, emailConfirmed: confirmed }),
      'GET /plan/api/account/email-confirmation': () => json({ confirmed: false, email: 'dana@example.com', confirmedAt: null, codeSentAt: 'x', codeExpiresAt: 'y' }),
      'POST /plan/api/account/email-confirmation/verify': () => {
        confirmed = true
        return json({ confirmed: true, email: 'dana@example.com', confirmedAt: 'now', codeSentAt: 'x', codeExpiresAt: 'y' })
      },
      [`POST /plan/api/join/${SLUG}`]: () => json({ planId: 'p1', status: 'OnTheSide', alreadyOnTheList: false }),
      'GET /plan/api/plans': () => json({ lead: [], helpPlan: [], playIn: [] }),
      [`GET /plan/api/join/${SLUG}`]: () => json(VIEW),
      [`GET /plan/api/join/${SLUG}/me`]: () => json(MINE),
      'GET /plan/api/store-links': () => json(LINKS),
    }))
    renderAt(`/confirm-email?join=${SLUG}`)
    await userEvent.click(await screen.findByLabelText('Digit 1'))
    await userEvent.paste('481205')
    await userEvent.click(screen.getByRole('button', { name: 'Confirm' }))
    await userEvent.click(await screen.findByRole('button', { name: 'Continue' }))

    expect(await screen.findByTestId('state-joined')).toBeInTheDocument()
    expect(await screen.findByTestId('get-tracking')).toBeInTheDocument()
  })
})
