import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt } from '@/test/render'
import { saveTokens } from '@/lib/session'

/* H01, the Units builder (#1020). These tests stand in for the acceptance criteria a machine can check
 * from the page alone: the structure renders, a full squad reads "full" as a word, a move hits the
 * right endpoint, rename/delete/add reach the API, and a name over the Tracking cap is named. The
 * native drag path is exercised by the Playwright test in e2e/smoke.spec.ts, which a jsdom test cannot
 * reproduce faithfully. */

const ROUTE = '/plans/p1/units'
const UNITS = 'GET /plan/api/plans/p1/units'

const player = (id: string, callsign: string, name: string, team: string | null = null, role: string | null = null) =>
  ({ id, callsign, name, teamAffiliation: team, role, unitRole: role === 'Squad leader' ? 'SquadLeader' : role === 'Platoon leader' ? 'PlatoonLeader' : 'Player' })

const full = Array.from({ length: 10 }, (_, i) => player(`sab${i}`, `S${i}`, `Saber ${i}`))

const TREE = {
  platoons: [
    { id: 'cmd', name: 'Command', isCommandElement: true, hqPlayers: [player('baron', 'BARON', 'Chris Tan')], squads: [] },
    {
      id: 'plt1',
      name: '1st Platoon',
      isCommandElement: false,
      hqPlayers: [],
      squads: [
        { id: 'viper', name: '1-1 Viper', players: [player('duke', 'DUKE', 'Sam Patel', null, 'Squad leader')] },
        { id: 'saber', name: '1-3 Saber', players: full },
        { id: 'dagger', name: '1-2 Dagger', players: [player('kite', 'KITE', 'Ivy Fox', 'Bravo-6'), player('duke2', 'ECHO', 'Tom Reed')] },
      ],
    },
    {
      id: 'plt2',
      name: '2nd Platoon',
      isCommandElement: false,
      hqPlayers: [],
      squads: [{ id: 'lance', name: '2-1 Lance', players: [player('lynx', 'LYNX', 'Zoe Park', null, 'Squad leader')] }],
    },
  ],
  unassignedPlayers: [
    player('bishop', 'BISHOP', 'Kai Lund', 'Bravo-6'),
    player('drake', 'DRAKE', 'Omar Haddad', 'Bravo-6'),
  ],
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

const noContent = () => new Response(null, { status: 204 })

type Call = { key: string; body: unknown }

/**
 * Mount the page with a fetch stub that answers GET units and account, records every mutation it sees,
 * and returns 204 for it. `overrides` replaces a handler by `METHOD /path` key, for a refusal response.
 * `calls` lets a test assert the move or edit reached the right endpoint with the right body.
 */
function mount(overrides: Record<string, (init?: RequestInit) => Response> = {}, tree: unknown = TREE) {
  const calls: Call[] = []
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input: RequestInfo | URL, init?: RequestInit) => {
    const raw = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url
    const path = new URL(raw, 'http://test').pathname
    const method = (init?.method ?? 'GET').toUpperCase()
    const key = `${method} ${path}`
    const body = init?.body ? JSON.parse(init.body as string) : null
    if (method !== 'GET') calls.push({ key, body })
    if (overrides[key]) return overrides[key](init)
    if (key === 'GET /plan/api/account') return json(ACCOUNT)
    if (key === UNITS) return json(tree)
    if (method !== 'GET') return noContent()
    throw new Error(`Unexpected fetch: ${key}`)
  })
  renderAt(ROUTE)
  return { calls }
}

const B = '/plan/api/plans/p1'

describe('Units builder H01 (#1020)', () => {
  it('renders the side summary, the platoons, squads and the not-assigned list', async () => {
    mount()
    expect(await screen.findByTestId('units-page')).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Units' })).toBeInTheDocument()
    expect(screen.getByTestId('platoon-cmd')).toHaveTextContent('Command')
    expect(screen.getByTestId('platoon-plt1')).toHaveTextContent('1st Platoon')
    expect(screen.getByTestId('squad-viper')).toHaveTextContent('1-1 Viper')
    const na = screen.getByTestId('not-assigned')
    expect(na).toHaveTextContent('Not assigned')
    expect(na).toHaveTextContent('Bravo-6')
  })

  it('marks a full squad with the word "full", not amber alone', async () => {
    mount()
    await screen.findByTestId('units-page')
    expect(screen.getByTestId('squad-full-saber')).toHaveTextContent('full')
    expect(screen.getByTestId('squad-count-saber')).toHaveTextContent('10/10')
    expect(screen.queryByTestId('squad-full-viper')).not.toBeInTheDocument()
  })

  it('moves one player into a squad through the Move to menu', async () => {
    const user = userEvent.setup()
    const { calls } = mount()
    await screen.findByTestId('units-page')

    await user.click(within(screen.getByTestId('player-bishop')).getByTestId('move-bishop'))
    await user.click(await screen.findByRole('menuitem', { name: '1-1 Viper' }))

    const put = calls.find((c) => c.key === `PUT ${B}/players/bishop/squad`)
    expect(put?.body).toEqual({ squadId: 'viper' })
  })

  it('sets the real unit role from the row menu, and shows SL from it (#1247)', async () => {
    const user = userEvent.setup()
    const { calls } = mount()
    await screen.findByTestId('units-page')

    // DUKE is a squad leader by unitRole, so the badge shows it. The free-text label alone gives no badge.
    expect(within(screen.getByTestId('player-duke')).getByText('SL')).toBeInTheDocument()
    // m17: the row itself holds no select, so the name keeps its width. The select is in the row menu.
    expect(screen.queryByTestId('unit-role-duke')).not.toBeInTheDocument()
    await user.click(within(screen.getByTestId('player-duke')).getByTestId('move-duke'))
    expect(within(screen.getByTestId('move-menu')).getByTestId('unit-role-duke')).toHaveValue('squadLeader')

    await user.selectOptions(screen.getByTestId('unit-role-duke'), 'platoonLeader')
    expect(calls.find((c) => c.key === `PATCH ${B}/players/duke/unit-role`)?.body).toEqual({ unitRole: 'platoonLeader' })
  })

  it('offers no unit role in the menu of a player who is not in a unit (#1247)', async () => {
    const user = userEvent.setup()
    mount()
    await screen.findByTestId('units-page')
    // A leader needs a unit. Control: the menu opens, and holds the move targets but no role select.
    await user.click(within(screen.getByTestId('player-bishop')).getByTestId('move-bishop'))
    expect(await screen.findByRole('menuitem', { name: '1-1 Viper' })).toBeInTheDocument()
    expect(screen.queryByTestId('unit-role-bishop')).not.toBeInTheDocument()
  })

  it('refuses a full squad as a move target (disabled in the menu)', async () => {
    const user = userEvent.setup()
    mount()
    await screen.findByTestId('units-page')
    await user.click(within(screen.getByTestId('player-bishop')).getByTestId('move-bishop'))
    expect(await screen.findByRole('menuitem', { name: /1-3 Saber · full/ })).toBeDisabled()
  })

  it('moves several selected players at once with bulk-assign', async () => {
    const user = userEvent.setup()
    const { calls } = mount()
    await screen.findByTestId('units-page')

    await user.keyboard('{Control>}')
    await user.click(screen.getByTestId('player-bishop'))
    await user.click(screen.getByTestId('player-drake'))
    await user.keyboard('{/Control}')

    await user.click(within(screen.getByTestId('player-bishop')).getByTestId('move-bishop'))
    await user.click(await screen.findByRole('menuitem', { name: '1-1 Viper' }))

    const bulk = calls.find((c) => c.key === `POST ${B}/players/bulk-assign`)
    expect(bulk?.body).toEqual({ playerIds: ['bishop', 'drake'], destination: 'squad:viper' })
  })

  it('renames a squad', async () => {
    const user = userEvent.setup()
    const { calls } = mount()
    await screen.findByTestId('units-page')

    await user.click(screen.getByTestId('squad-name-viper-rename'))
    const input = screen.getByTestId('squad-name-viper-input')
    await user.clear(input)
    await user.type(input, '1-1 Lance')
    await user.click(screen.getByTestId('squad-name-viper-save'))

    expect(calls.find((c) => c.key === `PUT ${B}/squads/viper`)?.body).toEqual({ name: '1-1 Lance' })
  })

  it('deletes a platoon after a confirm step', async () => {
    const user = userEvent.setup()
    const { calls } = mount()
    await screen.findByTestId('units-page')

    await user.click(screen.getByTestId('platoon-name-plt1-delete'))
    expect(calls.find((c) => c.key === `DELETE ${B}/platoons/plt1`)).toBeUndefined()
    await user.click(screen.getByTestId('platoon-name-plt1-delete-confirm'))
    expect(calls.find((c) => c.key === `DELETE ${B}/platoons/plt1`)).toBeTruthy()
  })

  it('adds a platoon', async () => {
    const user = userEvent.setup()
    const { calls } = mount()
    await screen.findByTestId('units-page')

    await user.click(screen.getByTestId('add-platoon'))
    await user.type(screen.getByTestId('add-platoon-input'), '2nd Platoon')
    await user.click(screen.getByRole('button', { name: 'Add' }))

    expect(calls.find((c) => c.key === `POST ${B}/platoons`)?.body).toEqual({ name: '2nd Platoon' })
  })

  it('names a too-long unit name instead of a raw error', async () => {
    const user = userEvent.setup()
    mount({ [`POST ${B}/platoons`]: () => json({ reason: 'nameTooLong', error: 'name too long' }, 400) })
    await screen.findByTestId('units-page')

    await user.click(screen.getByTestId('add-platoon'))
    await user.type(screen.getByTestId('add-platoon-input'), 'A platoon name that is far too long')
    await user.click(screen.getByRole('button', { name: 'Add' }))

    expect(await screen.findByTestId('units-error')).toHaveTextContent('32 characters')
  })

  /* H02 (#1021). The sheet is the phone's way to move a player. A test DOM has no CSS, so it renders
   * beside the desktop menu; the Playwright test at 390 checks which one a phone really shows. */
  describe('the phone move sheet (H02)', () => {
    const openSheet = async (user: ReturnType<typeof userEvent.setup>, id = 'bishop') => {
      await screen.findByTestId('units-page')
      await user.click(within(screen.getByTestId(`player-${id}`)).getByTestId(`move-${id}`))
      return await screen.findByTestId('move-sheet')
    }

    it('names the player and says where they are now', async () => {
      const user = userEvent.setup()
      mount()
      const sheet = await openSheet(user)
      expect(within(sheet).getByRole('heading', { name: 'Move BISHOP' })).toBeInTheDocument()
      expect(sheet).toHaveTextContent('Kai Lund · not assigned · Bravo-6')
    })

    it('sets the unit role from the sheet, because the row select is desktop only (#1247)', async () => {
      const user = userEvent.setup()
      const { calls } = mount()
      const sheet = await openSheet(user, 'duke')
      expect(within(sheet).getByTestId('sheet-unit-role')).toHaveValue('squadLeader')
      await user.selectOptions(within(sheet).getByTestId('sheet-unit-role'), 'platoonLeader')
      expect(calls.find((c) => c.key === `PATCH ${B}/players/duke/unit-role`)?.body).toEqual({ unitRole: 'platoonLeader' })
    })

    it('shows each squad count, the club-mates it holds, and the word "full"', async () => {
      const user = userEvent.setup()
      mount()
      const sheet = await openSheet(user)
      // KITE is in Bravo-6 and sits in 1-2 Dagger, so Dagger holds one club-mate of BISHOP.
      expect(within(sheet).getByRole('radio', { name: /1-2 Dagger/ })).toHaveAccessibleName(/2\/10 · 1 from Bravo-6/)
      expect(within(sheet).getByRole('radio', { name: /1-3 Saber/ })).toBeDisabled()
      expect(within(sheet).getByRole('radio', { name: /1-3 Saber/ })).toHaveAccessibleName(/10\/10 · full/)
    })

    it('moves only after a squad is chosen and Move to is pressed', async () => {
      const user = userEvent.setup()
      const { calls } = mount()
      const sheet = await openSheet(user)
      const confirm = within(sheet).getByTestId('sheet-confirm')
      expect(confirm).toBeDisabled()
      expect(confirm).toHaveTextContent('Choose where to move')

      await user.click(within(sheet).getByRole('radio', { name: /1-2 Dagger/ }))
      expect(confirm).toHaveTextContent('Move to 1-2 Dagger')
      // Choosing is not moving: nothing was sent yet.
      expect(calls.filter((c) => c.key.includes('/players/'))).toHaveLength(0)

      await user.click(confirm)
      expect(calls.find((c) => c.key === `PUT ${B}/players/bishop/squad`)?.body).toEqual({ squadId: 'dagger' })
    })

    it('reaches every squad on the side through the platoon select', async () => {
      const user = userEvent.setup()
      mount()
      const sheet = await openSheet(user)
      const select = within(sheet).getByTestId('sheet-platoon')
      const reachable = new Set<string>()
      for (const platoon of TREE.platoons) {
        await user.selectOptions(select, platoon.id)
        for (const squad of platoon.squads) {
          expect(within(sheet).getByRole('radio', { name: new RegExp(squad.name) })).toBeInTheDocument()
          reachable.add(squad.id)
        }
      }
      const all = TREE.platoons.flatMap((p) => p.squads.map((q) => q.id))
      // A completeness guard: an empty loop would pass every assertion above.
      expect(all.length).toBeGreaterThanOrEqual(4)
      expect([...reachable].sort()).toEqual([...all].sort())
    })

    it('moves a player back to Not assigned, and Cancel sends nothing', async () => {
      const user = userEvent.setup()
      const { calls } = mount()
      let sheet = await openSheet(user, 'kite')
      await user.click(within(sheet).getByRole('button', { name: 'Cancel' }))
      expect(calls).toHaveLength(0)

      sheet = await openSheet(user, 'kite')
      await user.click(within(sheet).getByRole('radio', { name: /Not assigned/ }))
      await user.click(within(sheet).getByTestId('sheet-confirm'))
      expect(calls.find((c) => c.key === `PUT ${B}/players/kite/platoon`)?.body).toEqual({ platoonId: null })
    })
  })

  /* #1081, Review 2 Minor 24: a 300-player side has about 10 platoons. A full squad collapses to its
   * header, and from three platoons a picker shows one platoon at a time. */
  describe('a big side: full squads collapse, and a picker for 10 platoons (#1081)', () => {
    it('collapses a full squad to its header, and one button shows its rows', async () => {
      const user = userEvent.setup()
      mount()
      await screen.findByTestId('units-page')
      // Control: a squad with places left shows its rows and has no toggle.
      expect(screen.getByTestId('player-duke')).toBeInTheDocument()
      expect(screen.queryByTestId('squad-toggle-viper')).not.toBeInTheDocument()

      const toggle = screen.getByTestId('squad-toggle-saber')
      expect(toggle).toHaveTextContent('Show 10 players')
      expect(toggle).toHaveAttribute('aria-expanded', 'false')
      expect(screen.queryByTestId('player-sab0')).not.toBeInTheDocument()
      // The header still says "full" in words while the rows are hidden.
      expect(screen.getByTestId('squad-full-saber')).toHaveTextContent('full')

      await user.click(toggle)
      expect(toggle).toHaveAttribute('aria-expanded', 'true')
      expect(toggle).toHaveTextContent('Hide players')
      for (let i = 0; i < 10; i++) expect(screen.getByTestId(`player-sab${i}`)).toBeInTheDocument()
    })

    it('shows no picker for two platoons, which fit side by side', async () => {
      mount()
      await screen.findByTestId('units-page')
      expect(screen.getByTestId('platoon-plt1')).toBeInTheDocument()
      expect(screen.queryByTestId('platoon-picker')).not.toBeInTheDocument()
    })

    const TEN = {
      platoons: [
        TREE.platoons[0],
        ...Array.from({ length: 10 }, (_, i) => ({
          id: `p${i}`,
          name: `Platoon ${i + 1}`,
          isCommandElement: false,
          hqPlayers: [],
          squads: [{ id: `p${i}s`, name: `${i + 1}-1`, players: i === 3 ? full : [] }],
        })),
      ],
      unassignedPlayers: [],
    }

    it('lists all 10 platoons with their counts, and shows the one picked', async () => {
      const user = userEvent.setup()
      mount({}, TEN)
      await screen.findByTestId('units-page')
      const picker = screen.getByTestId('platoon-picker')
      expect(within(picker).getByTestId('platoon-pick-all')).toHaveAttribute('aria-pressed', 'true')
      expect(within(picker).getByTestId('platoon-pick-all')).toHaveTextContent('All platoons 10')
      expect(within(picker).getByTestId('platoon-pick-p3')).toHaveTextContent('Platoon 4 10/10')
      // "All platoons" shows each of the 10. A completeness guard: count them.
      expect(screen.getAllByTestId(/^platoon-p\d$/)).toHaveLength(10)

      await user.click(within(picker).getByTestId('platoon-pick-p7'))
      expect(within(picker).getByTestId('platoon-pick-p7')).toHaveAttribute('aria-pressed', 'true')
      expect(screen.getAllByTestId(/^platoon-p\d$/).map((e) => e.dataset.testid)).toEqual(['platoon-p7'])
      // The command element stays in view: it is not a platoon to pick.
      expect(screen.getByTestId('platoon-cmd')).toBeInTheDocument()

      // The phone select drives the same choice.
      await user.selectOptions(within(picker).getByTestId('platoon-pick-select'), 'p2')
      expect(screen.getAllByTestId(/^platoon-p\d$/).map((e) => e.dataset.testid)).toEqual(['platoon-p2'])
      await user.selectOptions(within(picker).getByTestId('platoon-pick-select'), 'all')
      expect(screen.getAllByTestId(/^platoon-p\d$/)).toHaveLength(10)
    })

    it('keeps every squad reachable from Move to while one platoon is shown', async () => {
      const user = userEvent.setup()
      mount({}, { ...TEN, unassignedPlayers: [player('bishop', 'BISHOP', 'Kai Lund')] })
      await screen.findByTestId('units-page')
      await user.click(screen.getByTestId('platoon-pick-p0'))
      await user.click(within(screen.getByTestId('player-bishop')).getByTestId('move-bishop'))
      // 10-1 is in a platoon the page does not show now; the menu still offers it.
      expect(await screen.findByRole('menuitem', { name: '10-1' })).toBeEnabled()
    })
  })

  it('holds a unit name field to the 32-character Tracking cap', async () => {
    const user = userEvent.setup()
    mount()
    await screen.findByTestId('units-page')
    await user.click(screen.getByTestId('add-platoon'))
    expect(screen.getByTestId('add-platoon-input')).toHaveAttribute('maxLength', '32')
  })
})
