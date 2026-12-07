import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const API = '/plan/api/plans/p1/change-requests'

const req = (id: string, callsign: string, name: string, now: string, note: string, extra: object = {}) => ({
  id, status: 'Pending', kind: 'squad', note, commanderNote: null, createdAt: new Date(Date.now() - 12 * 60000).toISOString(), resolvedAt: null,
  player: { id: `row-${id}`, name, callsign, team: null, platoonId: 'pl1', squadId: 'sq11', now },
  targetPlatoonId: null, targetSquadId: null, target: null, teamMatesBySquad: {}, ...extra,
})

const BOARD = {
  shortName: 'Raven',
  canDecide: true,
  waiting: [
    req('r1', 'WREN', 'Al Diaz', '1st Platoon · 1-1 Viper', 'Please put me with my team Bravo-6 in 1-2.', {
      targetSquadId: 'sq12', target: '1st Platoon · 1-2 Dagger', teamMatesBySquad: { sq12: 4 },
      player: { id: 'row-r1', name: 'Al Diaz', callsign: 'WREN', team: 'Bravo-6', platoonId: 'pl1', squadId: 'sq11', now: '1st Platoon · 1-1 Viper' },
    }),
    req('r2', 'MOOSE', "Pat O'Neil", 'not assigned', 'I can only make Saturday.'),
  ],
  approved: [req('r3', 'ROOK', 'Ana Diaz', '1st Platoon · 1-2 Dagger', 'x', { status: 'Approved' })],
  denied: [],
  squads: [
    { id: 'sq11', name: '1-1 Viper', platoonId: 'pl1', platoonName: '1st Platoon', players: 9 },
    { id: 'sq12', name: '1-2 Dagger', platoonId: 'pl1', platoonName: '1st Platoon', players: 8 },
  ],
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

const mount = (board: object = BOARD, extra: Record<string, (init?: RequestInit) => Response> = {}) => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({ 'GET /plan/api/account': () => json(ACCOUNT), [`GET ${API}/board`]: () => json(board), ...extra }),
  )
  renderAt('/plans/p1/change-requests')
}

describe('R05: Change requests (#1038)', () => {
  it('shows the empty state from the board, with no button', async () => {
    mount({ ...BOARD, waiting: [], approved: [], denied: [] })
    const empty = await screen.findByTestId('no-requests')
    expect(within(empty).getByRole('heading', { name: 'No change requests' })).toBeInTheDocument()
    expect(within(empty).getByText('Players ask from their event page. You get an email for each one.')).toBeInTheDocument()
    expect(within(empty).queryByRole('button')).not.toBeInTheDocument()
  })

  it('draws the three tabs with counts and the waiting cards', async () => {
    mount()
    const tabs = await screen.findAllByRole('tab')
    expect(tabs.map((t) => t.textContent)).toEqual(['Waiting2', 'Approved1', 'Denied0'])
    const cards = screen.getByTestId('request-cards')
    expect(within(cards).getAllByRole('listitem')).toHaveLength(2)
    expect(within(cards).getByText('Now: not assigned')).toBeInTheDocument()
    expect(within(cards).getByText('“Please put me with my team Bravo-6 in 1-2.”')).toBeInTheDocument()
  })

  it('approves with the asked-for squad, the team hint, a note and the email choice', async () => {
    let sent: unknown = null
    mount(BOARD, {
      [`POST ${API}/r1/approve`]: (init) => {
        sent = JSON.parse(String(init?.body))
        return new Response(null, { status: 204 })
      },
    })
    const decide = await screen.findByTestId('decide')
    expect(within(decide).getByRole('heading', { name: 'Move WREN' })).toBeInTheDocument()
    expect(within(decide).getByLabelText('To')).toHaveValue('sq12')
    expect(within(decide).getByTestId('team-hint')).toHaveTextContent('4 of the 8 players in 1-2 Dagger are on team Bravo-6.')
    await userEvent.type(within(decide).getByLabelText('Note to the player (optional)'), 'Done, see you at the gate.')
    await userEvent.click(within(decide).getByLabelText('Email WREN'))
    await userEvent.click(within(decide).getByRole('button', { name: 'Approve and move' }))
    await vi.waitFor(() => expect(sent).toEqual({ platoonId: 'pl1', squadId: 'sq12', commanderNote: 'Done, see you at the gate.', notify: false }))
  })

  it('asks for a reason before it denies', async () => {
    let sent: unknown = null
    mount(BOARD, {
      [`POST ${API}/r1/deny`]: (init) => {
        sent = JSON.parse(String(init?.body))
        return new Response(null, { status: 204 })
      },
    })
    const decide = await screen.findByTestId('decide')
    await userEvent.click(within(decide).getByRole('button', { name: 'Deny…' }))
    const deny = within(decide).getByRole('button', { name: 'Deny request' })
    expect(deny).toBeDisabled()
    await userEvent.type(within(decide).getByLabelText('Reason the player sees'), '1-2 is full.')
    await userEvent.click(deny)
    await vi.waitFor(() => expect(sent).toEqual({ commanderNote: '1-2 is full.', notify: true }))
  })

  it('shows a unit leader the requests and no decision buttons', async () => {
    mount({ ...BOARD, canDecide: false, squads: [] })
    expect(await screen.findByTestId('request-cards')).toBeInTheDocument()
    expect(screen.queryByTestId('decide')).not.toBeInTheDocument()
    expect(screen.getByText(/The faction leader and co-leaders decide/)).toBeInTheDocument()
  })
})

describe('Request a change, the player side (#1038)', () => {
  const ME = { id: 'row', name: 'Al Diaz', callsign: 'WREN', teamAffiliation: 'Bravo-6', role: 'player', platoon: { id: 'pl1', name: '1st Plt' }, squad: { id: 'sq11', name: '1-1 Viper' }, isAssigned: true }
  const UNITS = {
    platoons: [
      { id: 'pl1', name: '1st Plt', isCommandElement: false, squads: [{ id: 'sq11', name: '1-1 Viper', players: [] }, { id: 'sq12', name: '1-2 Dagger', players: [1, 2, 3, 4, 5, 6, 7, 8] }] },
      { id: 'pl2', name: '2nd Plt', isCommandElement: false, squads: [] },
    ],
  }

  const mountPlayer = (mine: object | null, extra: Record<string, (init?: RequestInit) => Response> = {}) => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans/p1/my-assignment': () => json(ME),
        'GET /plan/api/plans/p1/units': () => json(UNITS),
        [`GET ${API}/mine`]: () => (mine ? json(mine) : new Response(null, { status: 204 })),
        ...extra,
      }),
    )
    renderAt('/plans/p1/request-change')
  }

  it('says where the player is and sends what they chose', async () => {
    let sent: unknown = null
    mountPlayer(null, {
      [`POST ${API}`]: (init) => {
        sent = JSON.parse(String(init?.body))
        return json({ id: 'r9', status: 'Pending' }, 201)
      },
    })
    expect(await screen.findByTestId('you-are-in')).toHaveTextContent('1st Plt › 1-1 Viper')
    const target = screen.getByLabelText('Which squad? (optional)') as HTMLSelectElement
    // Their own squad is not offered.
    expect(Array.from(target.options).map((o) => o.textContent)).toEqual(['Any', '1-2 Dagger (8)'])
    await userEvent.selectOptions(target, 'sq12')
    await userEvent.type(screen.getByLabelText('Why'), 'Please put me with my team Bravo-6 in 1-2.')
    await userEvent.click(screen.getByRole('button', { name: 'Send request' }))
    await vi.waitFor(() =>
      expect(sent).toEqual({ note: 'Please put me with my team Bravo-6 in 1-2.', kind: 'squad', targetSquadId: 'sq12', targetPlatoonId: null }),
    )
  })

  it('shows a waiting request with a way to cancel it', async () => {
    mountPlayer({ id: 'r9', note: 'With my team.', status: 'Pending', commanderNote: null, createdAt: '2026-12-06T00:00:00Z', resolvedAt: null, kind: 'squad', target: '1st Plt · 1-2 Dagger' })
    const card = await screen.findByTestId('pending-request')
    expect(within(card).getByText('Move to 1st Plt · 1-2 Dagger')).toBeInTheDocument()
    expect(within(card).getByRole('button', { name: 'Cancel request' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Send request' })).not.toBeInTheDocument()
  })
})
