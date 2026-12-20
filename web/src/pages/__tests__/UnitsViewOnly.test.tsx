import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import { ACCOUNT, DEFAULT_OVERVIEW, json, renderAt } from '@/test/render'
import { saveTokens } from '@/lib/session'

/* H03, the Units page for a unit leader (#1021). The point of the page is what it does NOT do, so most
 * of these tests assert the absence of every control the builder has. The control test is the staff
 * case: without it, "a leader sees no controls" would also pass if nobody saw any. The API side of
 * "unit leaders cannot edit" is HierarchyTests.Unit_leaders_can_read_the_units_but_cannot_rename_or_delete_them. */

const ROUTE = '/plans/p1/units'

const player = (id: string, callsign: string, name: string, role: string | null = null) =>
  ({ id, callsign, name, teamAffiliation: null, role, unitRole: role === 'Squad leader' ? 'SquadLeader' : role === 'Platoon leader' ? 'PlatoonLeader' : 'Player' })

const TREE = {
  platoons: [
    { id: 'cmd', name: 'Command', isCommandElement: true, hqPlayers: [player('baron', 'BARON', 'Chris Tan')], squads: [] },
    {
      id: 'plt1',
      name: '1st Platoon “Hammer”',
      isCommandElement: false,
      hqPlayers: [player('knox', 'KNOX', 'Marcus Lee', 'Platoon leader')],
      squads: [
        { id: 'viper', name: '1-1 Viper', players: [player('viper1', 'VIPER', 'Dana Ruiz', 'Squad leader'), player('shade', 'SHADE', 'Ed Cole')] },
        { id: 'saber', name: '1-3 Saber', players: Array.from({ length: 10 }, (_, i) => player(`s${i}`, `S${i}`, `Saber ${i}`)) },
      ],
    },
    { id: 'plt2', name: '2nd Platoon “Anvil”', isCommandElement: false, hqPlayers: [], squads: [{ id: 'lance', name: '2-1 Lance', players: [player('lynx', 'LYNX', 'Zoe Park')] }] },
  ],
  unassignedPlayers: [player('bishop', 'BISHOP', 'Kai Lund')],
}

const ASSIGNMENT = {
  id: 'knox', name: 'Marcus Lee', callsign: 'KNOX', teamAffiliation: null, role: 'Platoon leader',
  platoon: { id: 'plt1', name: '1st Platoon “Hammer”' }, squad: null, isAssigned: true,
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

function mount(role: string, assignment: object = ASSIGNMENT, callsign: string | null = 'KNOX') {
  const writes: string[] = []
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input: RequestInfo | URL, init?: RequestInit) => {
    const raw = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url
    const key = `${(init?.method ?? 'GET').toUpperCase()} ${new URL(raw, 'http://test').pathname}`
    if (!key.startsWith('GET')) writes.push(key)
    if (key === 'GET /plan/api/account') return json(ACCOUNT)
    if (key === 'GET /plan/api/plans/p1/units') return json(TREE)
    if (key === 'GET /plan/api/plans/p1/my-assignment') return json(assignment)
    throw new Error(`Unexpected fetch: ${key}`)
  })
  renderAt(ROUTE, { overview: { ...DEFAULT_OVERVIEW, myRole: role, myCallsign: callsign } })
  return { writes }
}

describe('Units view only H03 (#1021)', () => {
  it('shows a platoon leader their own platoon open, with the banner from the board', async () => {
    mount('platoonLeader')
    const note = await screen.findByTestId('view-only-note')
    expect(note).toHaveTextContent('View only.')
    expect(note).toHaveTextContent('You lead 1st Platoon “Hammer”.')
    expect(note).toHaveTextContent('BARON and the co-leaders change assignments; players ask with a change request.')
    expect(within(note).getByRole('link', { name: 'change request' })).toHaveAttribute('href', '/plans/p1/request-change')

    const mine = screen.getByTestId('my-platoon')
    expect(mine).toHaveTextContent('1st Platoon “Hammer” · your platoon')
    expect(mine).toHaveTextContent('Leader KNOX (you)')
    expect(within(mine).getByTestId('squad-viper')).toHaveTextContent('VIPER')
    // The full squad reads "full" as a word here too.
    expect(within(mine).getByTestId('squad-full-saber')).toHaveTextContent('full')
  })

  it('says which squad a squad leader leads', async () => {
    mount('squadLeader', { ...ASSIGNMENT, callsign: 'VIPER', role: 'Squad leader', squad: { id: 'viper', name: '1-1 Viper' } }, 'VIPER')
    expect(await screen.findByTestId('view-only-note')).toHaveTextContent('You lead 1-1 Viper.')
  })

  it('collapses every other unit into a row with its counts', async () => {
    mount('platoonLeader')
    await screen.findByTestId('units-view-only')
    const command = screen.getByTestId('other-cmd')
    const anvil = screen.getByTestId('other-plt2')
    expect(command).toHaveTextContent('Command')
    expect(command).toHaveTextContent('BARON · 1 players')
    expect(anvil).toHaveTextContent('2nd Platoon “Anvil”')
    expect(anvil).toHaveTextContent('no leader yet · 1 players · 1 squad')
    // Collapsed until opened, and the leader's own platoon is not repeated in the list.
    expect(anvil).not.toHaveAttribute('open')
    expect(screen.queryByTestId('other-plt1')).not.toBeInTheDocument()
    expect(screen.getByText('Only Raven is planned here.')).toBeInTheDocument()
  })

  it('offers no way to edit: no drag handles, no Move to, no add, rename or delete', async () => {
    const { writes } = mount('platoonLeader')
    const page = await screen.findByTestId('units-view-only')

    expect(page.querySelectorAll('[draggable]')).toHaveLength(0)
    expect(screen.queryByTestId('units-page')).not.toBeInTheDocument()
    expect(screen.queryByTestId('add-platoon')).not.toBeInTheDocument()
    expect(screen.queryByTestId('not-assigned')).not.toBeInTheDocument()
    for (const name of [/move/i, /rename/i, /delete/i, /^add/i]) {
      expect(within(page).queryAllByRole('button', { name })).toHaveLength(0)
    }
    expect(writes).toEqual([])
  })

  it('a plain player gets the view-only page too, with no "You lead" line', async () => {
    mount('player', { ...ASSIGNMENT, role: null, callsign: 'SHADE', platoon: { id: 'plt1', name: '1st Platoon “Hammer”' }, squad: { id: 'viper', name: '1-1 Viper' } }, 'SHADE')
    const note = await screen.findByTestId('view-only-note')
    expect(note).not.toHaveTextContent('You lead')
    expect(screen.queryByTestId('add-platoon')).not.toBeInTheDocument()
  })

  // The control: a co-leader still gets the builder at the same URL.
  it('control: a co-leader gets the builder, with its edit controls', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (input: RequestInfo | URL, init?: RequestInit) => {
      const raw = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url
      const key = `${(init?.method ?? 'GET').toUpperCase()} ${new URL(raw, 'http://test').pathname}`
      if (key === 'GET /plan/api/account') return json(ACCOUNT)
      if (key === 'GET /plan/api/plans/p1/units') return json(TREE)
      throw new Error(`Unexpected fetch: ${key}`)
    })
    renderAt(ROUTE, { overview: { ...DEFAULT_OVERVIEW, myRole: 'coLeader' } })
    expect(await screen.findByTestId('units-page')).toBeInTheDocument()
    expect(screen.getByTestId('add-platoon')).toBeInTheDocument()
    expect(screen.queryByTestId('units-view-only')).not.toBeInTheDocument()
  })
})
