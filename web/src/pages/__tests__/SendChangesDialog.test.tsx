import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'
import type { SendChangesView, TrackingStatusView } from '@/lib/api'

const STATUS: TrackingStatusView = {
  sent: true, stateWord: 'In Tracking', sideName: 'Raven', sentAt: '2026-12-11T18:00:00Z', gameName: 'OP: KESTREL RIDGE', startsAt: '2026-12-12T15:00:00Z',
  timeZone: 'America/Chicago', gameState: 'Scheduled', read: 'ok', readProblem: null, inTracking: 164, emailed: 141, notConfirmed: 23, gameDay: null, walkUp: null,
  pending: [{ kind: 'roster', count: 2 }], players: [],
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

function show(view: Partial<SendChangesView> = {}, status = 200) {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/plans/p1/send/tracking': () => json(STATUS),
      'GET /plan/api/plans/p1/send/changes': () => json({ ...VIEW, ...view }, status),
    }),
  )
  renderAt('/plans/p1/tracking')
}

async function open() {
  await userEvent.click(await screen.findByRole('button', { name: 'Review and send' }))
  return screen.findByRole('dialog', { name: /Send changes to/ })
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

describe('G06: send changes to Raven\'s game (#1064)', () => {
  it('lists the board\'s changes, counts seven, and greys the rename out with no tick', async () => {
    show()
    const dlg = await open()
    expect(await within(dlg).findByRole('heading', { name: 'Send changes to Raven’s game' })).toBeInTheDocument()
    expect(within(dlg).getAllByTestId('change')).toHaveLength(8)
    expect(within(dlg).getAllByRole('checkbox')).toHaveLength(7)
    expect(within(dlg).getByTestId('send-changes-button')).toHaveTextContent('Send 7 changes')
    const rename = within(dlg).getByText('Unit renamed: 2-2 Arrow → 2-2 Lance II').closest('li')!
    expect(within(rename).queryByRole('checkbox')).toBeNull()
    expect(rename).toHaveTextContent('Tracking cannot rename a unit yet. Stays in Planning.')
    expect(within(dlg).getByText('NEW TRACKING WORK')).toBeInTheDocument()
    expect(dlg).toHaveTextContent('Unticked changes wait for the next update.')
  })

  it('counts only the ticked changes on the button', async () => {
    show()
    const dlg = await open()
    await userEvent.click(await within(dlg).findByRole('checkbox', { name: 'AO edge moved 80 m north' }))
    await userEvent.click(within(dlg).getByRole('checkbox', { name: 'BISHOP removed' }))
    expect(within(dlg).getByTestId('send-changes-button')).toHaveTextContent('Send 5 changes')
  })

  it('does not send in this release: the button is off and says so, and shows no internal labels', async () => {
    show()
    const dlg = await open()
    await within(dlg).findAllByTestId('change')
    const send = within(dlg).getByTestId('send-changes-button')
    expect(send).toBeDisabled()
    expect(send).toHaveAttribute('title', 'Sending changes opens in a later release')
    expect(dlg.textContent).not.toMatch(/#\d{3,}|Sonnet|TODO/)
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
