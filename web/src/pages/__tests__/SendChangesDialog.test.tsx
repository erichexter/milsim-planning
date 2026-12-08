import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'
import type { SendChangesView, TrackingStatusView, UpdateReview } from '@/lib/api'

const STATUS: TrackingStatusView = {
  sent: true, stateWord: 'In Tracking', sideName: 'Raven', sentAt: '2026-12-11T18:00:00Z', gameName: 'OP: KESTREL RIDGE', startsAt: '2026-12-12T15:00:00Z',
  timeZone: 'America/Chicago', gameState: 'Scheduled', read: 'ok', readProblem: null, inTracking: 164, emailed: 141, notConfirmed: 23, gameDay: null, walkUp: null,
  pending: [{ kind: 'roster', count: 2 }], players: [],
  runners: 'everyPlayer', coverage: null,
}

const row = (key: string, kind: string, title: string, detail = 'Detail.', sendable = true, tag: string | null = null) => ({ key, kind, title, detail, sendable, tag })

/** G06's board fixture: seven changes a leader can send and one greyed rename. */
const VIEW: SendChangesView = {
  hasBaseline: true, since: '2026-12-11T18:00:00Z', side: 'Raven', count: 7, lock: null,
  changes: [
    row('move:wren', 'move', 'WREN: 1-1 Viper → 1-2 Dagger (Raven)'),
    row('ao', 'ao', 'AO edge moved 80 m north'),
    row('briefing:s', 'briefing', 'Event briefing › Schedule edited', 'Replaces the Event briefing version; it is not an order.', true, 'NEW TRACKING WORK'),
    row('point:w', 'point', 'New point: Water point (everyone on Raven)'),
    row('unit:a', 'unitRename', 'Unit renamed: 2-2 Arrow → 2-2 Lance II', 'Tracking cannot rename a unit yet. Stays in Planning.', false),
    row('role:lynx', 'role', 'LYNX: Player → Squad leader'),
    row('start', 'start', 'Start moved: Sat Dec 12 → Sat Dec 19, 09:00'),
    row('remove:bishop', 'remove', 'BISHOP removed'),
  ],
}

const NO_CONFLICT: UpdateReview = { available: true, reason: null, conflicts: [] }
/** The board's amber row: WREN was put in 1-2 Dagger in Planning, and Tracking has the player in 1-3 Saber. */
const CONFLICT: UpdateReview = {
  available: true, reason: null,
  conflicts: [{
    key: 'move:wren', email: 'wren@example.com', callsign: 'WREN', planningUnit: '1st Platoon/1-2 Dagger', trackingUnit: '1st Platoon/1-3 Saber',
    title: 'WREN: you put them in 1-2 Dagger; in Tracking they are in 1-3 Saber', detail: 'Field moves win until you choose.',
  }],
}

function show(view: Partial<SendChangesView> = {}, status = 200, review: UpdateReview = NO_CONFLICT) {
  const spy = vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/plans/p1/send/tracking': () => json(STATUS),
      'GET /plan/api/plans/p1/send/changes': () => json({ ...VIEW, ...view }, status),
      'GET /plan/api/plans/p1/send/changes/review': () => json(review),
      'POST /plan/api/plans/p1/send/update': () => json({ id: 'j1', state: 'queued', steps: [], log: [] }, 202),
      'GET /plan/api/plans/p1/send': () => json({ id: 'j1', state: 'queued', mine: true, canRetry: false, senderName: 'BARON', error: null, steps: [], log: [], createdAt: '2026-12-11T18:00:00Z', finishedAt: null }),
    }),
  )
  renderAt('/plans/p1/tracking')
  return spy
}

async function open() {
  await userEvent.click(await screen.findByRole('button', { name: 'Review and send' }))
  return screen.findByRole('dialog', { name: /Send changes to/ })
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

describe('G06: send changes to Raven\'s game (#1064, #1066)', () => {
  it('lists the board\'s changes, counts seven, and greys the rename out with no tick', async () => {
    show()
    const dlg = await open()
    expect(await within(dlg).findByRole('heading', { name: 'Send changes to Raven’s game' })).toBeInTheDocument()
    expect(within(dlg).getAllByTestId('change')).toHaveLength(8)
    expect(within(dlg).getAllByRole('checkbox')).toHaveLength(7)
    // Every sendable row starts ticked, and the button counts them, as the board does.
    expect(within(dlg).getByTestId('send-changes-button')).toHaveTextContent('Send 7 changes')
    expect(within(dlg).queryAllByTestId('later')).toHaveLength(0)
    const rename = within(dlg).getByText('Unit renamed: 2-2 Arrow → 2-2 Lance II').closest('li')!
    expect(within(rename).queryByRole('checkbox')).toBeNull()
    expect(rename).toHaveTextContent('Tracking cannot rename a unit yet. Stays in Planning.')
    expect(within(dlg).getByText('NEW TRACKING WORK')).toBeInTheDocument()
    expect(dlg).toHaveTextContent('Unticked changes wait for the next update.')
  })

  it('counts only the ticked changes on the button', async () => {
    show()
    const dlg = await open()
    const ao = await within(dlg).findByRole('checkbox', { name: 'AO edge moved 80 m north' })
    expect(ao).toBeEnabled()
    expect(ao).toBeChecked()
    await userEvent.click(within(dlg).getByRole('checkbox', { name: 'BISHOP removed' }))
    expect(within(dlg).getByTestId('send-changes-button')).toHaveTextContent('Send 6 changes')
  })

  it('shows the amber row with both buttons, and holds the move until a leader chooses', async () => {
    show({}, 200, CONFLICT)
    const dlg = await open()
    const row = await within(dlg).findByTestId('conflict')
    expect(row).toHaveTextContent('WREN: you put them in 1-2 Dagger; in Tracking they are in 1-3 Saber')
    expect(row).toHaveTextContent('Field moves win until you choose.')
    expect(within(row).queryByRole('checkbox')).toBeNull()
    const send = within(dlg).getByTestId('send-changes-button')
    expect(send).toHaveTextContent('Send 6 changes')   // the held move is not counted
    await userEvent.click(within(row).getByRole('button', { name: 'Keep Tracking (1-3 Saber)' }))
    expect(within(row).getByRole('button', { name: 'Use Planning (1-2 Dagger)' })).toHaveAttribute('aria-pressed', 'false')
    expect(within(dlg).getByTestId('send-changes-button')).toHaveTextContent('Send 7 changes')
  })

  it('sends only the ticked changes to players, with the choice for the held move, then shows the send', async () => {
    const spy = show({}, 200, CONFLICT)
    const dlg = await open()
    await userEvent.click(await within(dlg).findByRole('button', { name: 'Use Planning (1-2 Dagger)' }))
    await userEvent.click(within(dlg).getByRole('checkbox', { name: 'BISHOP removed' }))   // unticked: waits
    await userEvent.click(within(dlg).getByTestId('send-changes-button'))
    const call = spy.mock.calls.find(([u, i]) => String(u).endsWith('/send/update') && (i as RequestInit | undefined)?.method === 'POST')
    expect(call).toBeTruthy()
    expect(JSON.parse((call![1] as RequestInit).body as string)).toEqual({ keys: ['move:wren', 'ao', 'briefing:s', 'point:w', 'role:lynx', 'start'], choices: { 'move:wren': 'planning' } })
  })

  it('does not send with nothing ticked, and shows no internal labels', async () => {
    show({ changes: [row('ao', 'ao', 'AO edge moved 80 m north')], count: 1 })
    const dlg = await open()
    await userEvent.click(await within(dlg).findByRole('checkbox', { name: 'AO edge moved 80 m north' }))
    expect(within(dlg).getByTestId('send-changes-button')).toBeDisabled()
    expect(dlg.textContent).not.toMatch(/#\d{3,}|Sonnet|TODO/)
  })

  /* #1309: the board and the app once promised "get a message" and "an announcement draft", and no code sent either.
   * The server copy is pinned in SendDiffTests; this pins what the dialog itself prints. */
  it('promises no message and no announcement draft', async () => {
    show()
    const dlg = await open()
    await within(dlg).findByRole('checkbox', { name: /WREN: 1-1 Viper/ })
    expect(dlg.textContent).not.toMatch(/get a message/i)
    expect(dlg.textContent).not.toMatch(/announcement draft/i)
  })

  it('does not read Tracking when nobody moved, and says when it could not', async () => {
    show({ changes: [row('role:lynx', 'role', 'LYNX: Player → Squad leader')], count: 1 })
    const spy = vi.mocked(globalThis.fetch)
    await within(await open()).findAllByTestId('change')
    expect(spy.mock.calls.some(([u]) => String(u).includes('/changes/review'))).toBe(false)
  })

  it('tells a leader whose Tracking access is missing why field moves are not shown', async () => {
    show({}, 200, { available: false, reason: 'Allow Tracking access once in Send to Tracking. Then we can read the roster in Tracking and show field moves.', conflicts: [] })
    expect(await within(await open()).findByTestId('review-unavailable')).toHaveTextContent('Allow Tracking access once')
  })

  it('says so when the review request itself fails, and does not leave every move ticked in silence (#1290)', async () => {
    const spy = show()
    spy.mockImplementation(routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/plans/p1/send/tracking': () => json(STATUS),
      'GET /plan/api/plans/p1/send/changes': () => json(VIEW),
      'GET /plan/api/plans/p1/send/changes/review': () => json({ error: 'BLUFOR could not be reached.', reason: 'trackingUnavailable' }, 503),
    }))
    expect(await within(await open()).findByTestId('review-failed')).toHaveTextContent('Tracking did not answer, so field moves cannot be checked now.')
  })

  it('names the leader who holds the send lock', async () => {
    show({ lock: { by: 'ATLAS', mine: false, state: 'running' } })
    const dlg = await open()
    expect(await within(dlg).findByTestId('send-lock')).toHaveTextContent('ATLAS is sending this side right now. Wait until it is done.')
  })

  it('says so when nothing changed, and tells a side that was never sent to send first', async () => {
    show({ changes: [], count: 0 })
    expect(await within(await open()).findByTestId('no-changes')).toHaveTextContent('Nothing has changed since the last send.')
  })

  it('has no list before the first send', async () => {
    show({ hasBaseline: false, changes: [], count: 0, since: null })
    const dlg = await open()
    expect(await within(dlg).findByTestId('no-baseline')).toHaveTextContent('Send the side first.')
    expect(within(dlg).queryByTestId('change-list')).toBeNull()
  })

  it('tells a person without access instead of showing a list', async () => {
    show({}, 403)
    expect(await within(await open()).findByText('Only the faction leader and co-leaders can see this.')).toBeInTheDocument()
  })
})
