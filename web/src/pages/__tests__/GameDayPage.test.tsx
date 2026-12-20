import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'
import type { GameDayView } from '@/lib/api'

const VIEW: GameDayView = {
  sent: true, gameDay: true, sideName: 'Raven', day: '2026-12-12', gateOpensAt: '06:30:00', timeZone: 'America/Chicago',
  gameName: 'OP: KESTREL RIDGE', gameState: 'Active', read: 'ok', readProblem: null,
  checkedIn: 1, notCheckedIn: 2, walkUps: 9, total: 3, runners: 'everyPlayer', coverage: null,
  rows: [
    { playerId: 'pl1', name: 'Kai Lund', detail: 'Bravo-6', callsign: 'BISHOP', unit: '2nd Plt · 2-1', state: 'noAccount' },
    { playerId: 'pl2', name: 'Jo Becker', detail: null, callsign: 'HAWK', unit: '1st Plt · 1-2', state: 'notCheckedIn' },
    { playerId: null, name: 'JUNO', detail: null, callsign: 'JUNO', unit: null, state: 'checkedIn' },
  ],
}

function show(view: Partial<GameDayView> = {}) {
  const calls: string[] = []
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/plans/p1/send/game-day': () => json({ ...VIEW, ...view }),
      'PUT /plan/api/plans/p1/send/trackers/kai': () => { calls.push('mark kai'); return json({ setting: 'onePerSquad', marked: [] }) },
      'POST /plan/api/plans/p1/send/emails/dana/resend': () => { calls.push('resend dana'); return json({ playerId: 'dana', state: 'sent' }) },
      'POST /plan/api/plans/p1/send/emails/pl1/resend': () => { calls.push('resend pl1'); return json({ playerId: 'pl1', state: 'sent' }) },
    }),
  )
  renderAt('/plans/p1/game-day')
  return calls
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

describe('G05: game day (#1069)', () => {
  it('before game day shows the X02 empty state with the gate time and no button, list or count', async () => {
    show({ gameDay: false, rows: [], checkedIn: null, notCheckedIn: null, walkUps: null, total: null })
    expect(await screen.findByTestId('gate-line')).toHaveTextContent('Gate opens Sat 06:30')
    expect(screen.getByText('Who checked in to Tracking shows here on game day.')).toBeInTheDocument()
    const card = screen.getByTestId('game-day-empty')
    expect(within(card).queryByRole('button')).toBeNull()
    expect(screen.queryByTestId('counts')).toBeNull()
    expect(screen.queryByTestId('game-day-list')).toBeNull()
  })

  it('on game day draws the three counts as given and opens on Not checked in', async () => {
    show()
    expect(await screen.findByTestId('count-checked-in')).toHaveTextContent('1')
    expect(screen.getByTestId('count-not-checked-in')).toHaveTextContent('2')
    expect(screen.getByTestId('count-walk-ups')).toHaveTextContent('9')
    const rows = screen.getAllByTestId('game-day-row')
    expect(rows).toHaveLength(2)
    expect(rows[0]).toHaveTextContent('No account yet')
    expect(rows[1]).toHaveTextContent('Not checked in')
    expect(screen.queryByText('Checked in', { selector: 'td' })).toBeNull()
  })

  it('the Checked in and All tabs and the search filter the list', async () => {
    show()
    await screen.findByTestId('game-day-list')
    await userEvent.click(screen.getByRole('tab', { name: /^Checked in/ }))
    expect(screen.getAllByTestId('game-day-row')).toHaveLength(1)
    await userEvent.click(screen.getByRole('tab', { name: /^All/ }))
    expect(screen.getAllByTestId('game-day-row')).toHaveLength(3)
    await userEvent.type(screen.getByLabelText('Search callsign or name'), 'hawk')
    expect(screen.getAllByTestId('game-day-row')).toHaveLength(1)
  })

  it('the menu resends our email for a Planning player and offers none for a walk-up', async () => {
    const calls = show()
    await screen.findByTestId('game-day-list')
    await userEvent.click(screen.getByRole('button', { name: 'Actions for BISHOP' }))
    await userEvent.click(screen.getByRole('menuitem', { name: 'Resend our email (Planning)' }))
    expect(await screen.findByTestId('resend-result')).toHaveTextContent('The email went out again.')
    expect(calls).toEqual(['resend pl1'])

    await userEvent.click(screen.getByRole('tab', { name: /^Checked in/ }))
    await userEvent.click(screen.getByRole('button', { name: 'Actions for JUNO' }))
    expect(screen.queryByRole('menuitem', { name: 'Resend our email (Planning)' })).toBeNull()
    expect(screen.getByRole('menuitem', { name: 'Open in Tracking' })).toBeInTheDocument()
  })

  it('the menu\'s "Open in Tracking" opens this side\'s game (#1372)', async () => {
    show({ trackingEventId: '7b0c6f3e-1111-4222-8333-944455556666' })
    await screen.findByTestId('game-day-list')
    await userEvent.click(screen.getByRole('button', { name: 'Actions for BISHOP' }))
    expect(screen.getByRole('menuitem', { name: 'Open in Tracking' })).toHaveAttribute('href', '/airsoft/events/7b0c6f3e-1111-4222-8333-944455556666')
  })

  it('when Tracking could not be read it says so and draws no number', async () => {
    show({ read: 'unavailable', readProblem: 'BLUFOR Tracking did not answer. Try again in a moment.', rows: [], checkedIn: null, notCheckedIn: null, walkUps: null, total: null })
    expect(await screen.findByTestId('read-problem')).toHaveTextContent('did not answer')
    expect(screen.queryByTestId('counts')).toBeNull()
  })

  const COVER: Partial<GameDayView> = {
    runners: 'onePerSquad', rows: [], checkedIn: null, notCheckedIn: null, total: null,
    coverage: {
      setting: 'onePerSquad', basis: 'tracking', covered: 1, total: 2,
      squads: [
        { squadId: 's1', squad: '1-1 Viper', platoon: '1st Plt', covered: true, trackers: 1, leader: 'VIPER', leaderPlayerId: 'dana', members: [] },
        { squadId: 's2', squad: '1-2 Cobra', platoon: '1st Plt', covered: false, trackers: 0, leader: 'COBRA', leaderPlayerId: 'dana',
          members: [{ playerId: 'kai', name: 'Kai Lund', isTracker: false, isLeader: false }] },
      ],
    },
  }

  it('with one tracker per squad it shows squads, not players, and names the leader of a squad with none', async () => {
    show(COVER)
    expect(await screen.findByTestId('squads-covered')).toHaveTextContent('1 of 2')
    expect(screen.queryByTestId('game-day-list')).toBeNull()
    const rows = screen.getAllByTestId('squad-row')
    expect(rows[0]).toHaveAttribute('data-covered', 'true')
    expect(rows[1]).toHaveAttribute('data-covered', 'false')
    expect(within(rows[1]).getByTestId('squad-state')).toHaveTextContent('No tracker · ask COBRA')
    expect(within(rows[0]).queryByRole('button')).toBeNull()
  })

  it('resends to the squad leader and marks a tracker', async () => {
    const calls = show(COVER)
    await userEvent.click(await screen.findByRole('button', { name: 'Resend our email to COBRA' }))
    await userEvent.selectOptions(screen.getByLabelText('Mark a tracker in 1-2 Cobra'), 'kai')
    await userEvent.click(screen.getByRole('button', { name: 'Mark' }))
    await vi.waitFor(() => expect(calls).toEqual(['resend dana', 'mark kai']))
  })

  it('with the gate feature a scanned player shows as through the gate, with a count', async () => {
    show({
      gateScan: true, throughGate: 1,
      rows: VIEW.rows.map((r) => (r.callsign === 'BISHOP' ? { ...r, gateScannedAt: '2026-12-12T12:42:00Z' } : { ...r, gateScannedAt: null })),
    })
    expect(await screen.findByTestId('count-through-gate')).toHaveTextContent('1')
    const gate = screen.getAllByTestId('row-gate')
    expect(gate).toHaveLength(2)
    expect(gate[0]).toHaveTextContent('Through the gate 06:42')
    expect(gate[1]).toHaveTextContent('—')
  })

  it('without the gate feature the page has no gate count and no gate column', async () => {
    show()
    await screen.findByTestId('game-day-list')
    expect(screen.queryByTestId('count-through-gate')).toBeNull()
    expect(screen.queryByTestId('row-gate')).toBeNull()
    expect(screen.queryByText('Gate', { selector: 'th' })).toBeNull()
  })
})
