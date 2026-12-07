import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, DEFAULT_OVERVIEW, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'
import type { SendCheck, SendCheckRow } from '@/lib/api'

const row = (key: string, state: SendCheckRow['state'], title: string, detail: string, extra: Partial<SendCheckRow> = {}): SendCheckRow =>
  ({ key, state, title, detail, actionLabel: null, actionPath: null, items: [], ...extra })

const G09 = ['Emergency contacts', 'Ticket numbers', 'Join answers', 'Change requests', 'Announcements', 'The trace layer', 'Leaders-only points', 'Co-leaders-only sections', 'Unclaimed places']

const CHECK: SendCheck = {
  heading: { sideName: 'Task Force Raven', shortName: 'Raven', eventName: 'OP: KESTREL RIDGE', opforName: 'OPFOR' },
  readiness: { requiredTotal: 8, requiredReady: 7, toLookAt: 2, text: '7 of 8 ready' },
  canSend: false,
  required: [
    row('ao', 'ok', 'AO boundary', 'Drawn · 2.4 km²'),
    row('callsigns', 'fail', 'Callsigns unique and storable', '2 callsigns to fix. The send waits until every callsign is unique and storable.',
      { actionLabel: 'Fix', actionPath: 'roster', items: ['VIPER is used by 2 players', 'Sam Cole has no callsign'] }),
  ],
  recommended: [
    row('unconfirmed', 'warn', '23 emails not confirmed', 'Sent as players with no role until they confirm.', { actionLabel: 'Remind', actionPath: 'roster', items: ['VIPER', 'MAKO'] }),
    row('radio:FRS 3', 'warn', 'FRS 3 is used by two Raven nets', 'Anvil and Spear.', { actionLabel: 'Fix', actionPath: 'radio' }),
  ],
  preview: [
    { key: 'game', title: '1 game: OP: KESTREL RIDGE · Raven', detail: 'Owned by the sender. Only Raven (Task Force Raven): OPFOR is not in it and never needs BLUFOR.' },
    { key: 'start', title: 'Start time', detail: 'Sat Dec 12, 09:00. The end time and the time zone stay in Planning.' },
  ],
  notSent: G09.map((label, i) => ({ key: `k${i}`, label, detail: label === 'The trace layer' ? 'kestrel-field-map.pdf' : null })),
}

function show(check: SendCheck, games: unknown = { games: [] }, gamesStatus = 200) {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/plans/p1/send/check': () => json(check),
      'GET /plan/api/plans/p1/send/games': () => json(games, gamesStatus),
    }),
  )
  renderAt('/plans/p1/send')
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

describe('G01: the send check and preview (#1050)', () => {
  it('says what the page is for, in the board words, and names the side', async () => {
    show(CHECK)
    expect(await screen.findByRole('heading', { name: 'Send Raven to BLUFOR Tracking' })).toBeInTheDocument()
    expect(screen.getByText(/Creates Raven.s game in BLUFOR Tracking from this plan\. Only Raven is sent\./)).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'What Raven’s game in BLUFOR Tracking gets' })).toBeInTheDocument()
  })

  it('shows required rows as ok or failing and recommended rows as things to look at', async () => {
    show(CHECK)
    await screen.findByTestId('check')
    expect(screen.getByTestId('row-ao')).toHaveAttribute('data-state', 'ok')
    expect(screen.getByTestId('row-callsigns')).toHaveAttribute('data-state', 'fail')
    expect(screen.getByTestId('row-unconfirmed')).toHaveAttribute('data-state', 'warn')
    expect(within(screen.getByTestId('row-callsigns')).getByLabelText('Fix before sending')).toBeInTheDocument()
    expect(screen.getByRole('region', { name: 'Required' })).toBeInTheDocument()
    expect(screen.getByRole('region', { name: 'Recommended' })).toBeInTheDocument()
    expect(screen.getByTestId('readiness-text')).toHaveTextContent('7 of 8 ready')
  })

  it('lists the people behind a count, so "sent with no role" names them', async () => {
    show(CHECK)
    const unconfirmed = await screen.findByTestId('row-unconfirmed')
    expect(within(unconfirmed).getByText('Sent as players with no role until they confirm.')).toBeInTheDocument()
    expect(screen.getByTestId('items-unconfirmed')).toHaveTextContent('VIPER · MAKO')
    expect(screen.getByTestId('items-callsigns')).toHaveTextContent('VIPER is used by 2 players · Sam Cole has no callsign')
  })

  it('links each row to the screen that fixes it', async () => {
    show(CHECK)
    const fix = within(await screen.findByTestId('row-callsigns')).getByRole('link', { name: 'Fix' })
    expect(fix).toHaveAttribute('href', '/plans/p1/roster')
    expect(within(screen.getByTestId('row-radio:FRS 3')).getByRole('link', { name: 'Fix' })).toHaveAttribute('href', '/plans/p1/radio')
  })

  it('blocks Continue while a required row fails, and says how many', async () => {
    show(CHECK)
    const button = await screen.findByTestId('continue')
    expect(button).toBeDisabled()
    expect(screen.getByTestId('continue-note')).toHaveTextContent('Fix the 1 required row marked above first.')
  })

  it('says the send is not open yet, rather than offering a button that does nothing, when all is ready', async () => {
    show({ ...CHECK, canSend: true, required: [CHECK.required[0]], readiness: { requiredTotal: 1, requiredReady: 1, toLookAt: 0, text: 'Ready' } })
    await screen.findByTestId('check')
    expect(screen.getByTestId('continue')).toBeDisabled()
    expect(screen.getByTestId('continue-note')).toHaveTextContent('Everything required is ready. Sending is not open yet.')
  })

  it('lists what is not sent in the order and words of G09, with what Planning can count', async () => {
    show(CHECK)
    const box = await screen.findByTestId('not-sent')
    expect(box).toHaveTextContent(
      'Tracking gets each player’s email to match their account. Never sent: emergency contacts, ticket numbers, join answers, change requests, announcements, the trace layer, leaders-only points, co-leaders-only sections, unclaimed places.',
    )
    expect(screen.getByTestId('held-back')).toHaveTextContent('The trace layer: kestrel-field-map.pdf')
  })

  it('calls the opposing side what the plan calls it, and shows no internal label', async () => {
    show(CHECK)
    await screen.findByTestId('preview')
    expect(screen.getByTestId('preview')).toHaveTextContent('OPFOR is not in it and never needs BLUFOR.')
    const text = screen.getByTestId('send-page').textContent ?? ''
    // The board's own builder notes ("NEW TRACKING WORK") are not copy for a leader.
    expect(text).not.toMatch(/new tracking work|planning work|\bT1\b|\bG0\d\b|#\d{3,}/i)
  })

  it('offers a new game, the games the sender owns, and when, with the board defaults', async () => {
    show(CHECK, { games: [{ id: 'g1', name: 'Raven test game', startsAt: '2026-11-30T15:00:00+00:00', state: 'Scheduled', memberCount: 12 }] })
    expect(await screen.findByRole('radio', { name: 'A new Tracking game' })).toBeChecked()
    const owned = await screen.findByRole('radio', { name: /A Tracking game you own: Raven test game \(Nov 30\)/ })
    await userEvent.click(owned)
    expect(owned).toBeChecked()
    expect(screen.getByRole('radio', { name: 'The evening before, 18:00 (moves with the date)' })).toBeChecked()
    await userEvent.click(screen.getByRole('radio', { name: 'Now' }))
    expect(screen.getByRole('radio', { name: 'Now' })).toBeChecked()
  })

  it('still shows the check when Tracking cannot list the sender’s games', async () => {
    show(CHECK, { error: 'BLUFOR could not be reached.', reason: 'trackingUnavailable' }, 503)
    expect(await screen.findByTestId('games-error')).toHaveTextContent('Your Tracking games could not be loaded, so only a new game is offered.')
    expect(screen.getByRole('radio', { name: 'A new Tracking game' })).toBeChecked()
    expect(screen.getByTestId('row-ao')).toBeInTheDocument()
  })

  it('is for staff: a unit leader gets the E03 card, not the check', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({ 'GET /plan/api/account': () => json(ACCOUNT) }))
    renderAt('/plans/p1/send', { overview: { ...DEFAULT_OVERVIEW, myRole: 'squadLeader' } })
    expect(await screen.findByTestId('no-access-heading')).toBeInTheDocument()
    expect(screen.queryByTestId('send-page')).not.toBeInTheDocument()
  })

  it('says so when the check cannot be loaded', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({ 'GET /plan/api/account': () => json(ACCOUNT), 'GET /plan/api/plans/p1/send/check': () => json({ error: 'x', reason: 'boom' }, 500) }),
    )
    renderAt('/plans/p1/send')
    // A server fault is retried once, a second later, before the page gives up.
    expect(await screen.findByRole('alert', {}, { timeout: 4000 })).toHaveTextContent('The check could not be loaded. Try again in a moment.')
  })
})
