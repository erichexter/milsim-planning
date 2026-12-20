import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, DEFAULT_OVERVIEW, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const ROUTE = '/plans/p1/roster'
const API = 'GET /plan/api/plans/p1/roster'

const COUNTS = {
  all: 5, onTheSide: 2, notAssigned: 1, emailNotConfirmed: 1, joinedByLink: 1, waitingApproval: 1, waitlisted: 0,
}

const ROW = {
  id: 'r1', name: 'Dana Ruiz', email: 'dana@example.com', callsign: 'VIPER',
  team: 'Bravo-6', platoon: '1st Plt', squad: '1-1', unitRole: 'SquadLeader',
  emailConfirmed: true, joinedByLink: false, status: 'OnTheSide',
}

const WAITING = {
  ...ROW, id: 'r2', name: 'Alex Moreno', email: 'alex@example.com', callsign: null,
  platoon: null, squad: null, emailConfirmed: false, joinedByLink: true,
  status: 'WaitingForApproval',
}

const PAGE = { players: [ROW, WAITING], counts: COUNTS, matching: 2, page: 1, perPage: 50, showsEmails: true }

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

const mock = (page: unknown, extra: Record<string, () => Response> = {}) => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({ 'GET /plan/api/account': () => json(ACCOUNT), [API]: () => json(page), ...extra }),
  )
}

describe('Roster R01 R02 (#1007)', () => {
  it('shows the empty state copy from the X02 board', async () => {
    /* The wording is an acceptance criterion, so it is asserted and not left to drift.
     * This is the first screen a leader sees after they make a plan. */
    mock({ ...PAGE, players: [], counts: { ...COUNTS, all: 0 }, matching: 0 })
    renderAt(ROUTE)

    const empty = await screen.findByTestId('roster-empty')
    expect(empty).toHaveTextContent('No players yet')
    expect(empty).toHaveTextContent(
      'Upload the ticket export, paste names from Facebook or a group chat, or share the Raven link.',
    )
    expect(screen.getByRole('button', { name: 'Paste or import' })).toBeInTheDocument()
  })

  it('marks a row whose email is not confirmed', async () => {
    mock(PAGE)
    renderAt(ROUTE)
    expect(await screen.findByTestId('not-confirmed')).toHaveTextContent('Not confirmed')
  })

  it('offers approve and decline only for a player who waits for approval', async () => {
    mock(PAGE)
    renderAt(ROUTE)

    expect(await screen.findByTestId('approve-r2')).toBeInTheDocument()
    expect(screen.queryByTestId('approve-r1')).not.toBeInTheDocument()
  })

  it('approves through the recruiting endpoint and reloads', async () => {
    const approve = vi.fn(() => new Response(null, { status: 204 }))
    mock(PAGE, { 'POST /plan/api/plans/p1/recruiting/approvals/r2': approve })
    renderAt(ROUTE)

    await userEvent.click(await screen.findByTestId('approve-r2'))
    expect(approve).toHaveBeenCalled()
  })

  it('hides every address from a player, including the search placeholder', async () => {
    /* R01: "Emails are shown to co-leaders and unit leaders only." The server decides,
     * and this checks the screen agrees rather than showing a column of blanks. */
    /* The rows carry an address ON PURPOSE. The server nulls them, so a row with
     * email: null cannot show whether this component honours showsEmails at all.
     * Feeding it one it must refuse is the only way the test can see the defect. */
    mock({ ...PAGE, showsEmails: false })
    renderAt(ROUTE)

    await screen.findByTestId('roster-rows')
    expect(screen.queryByText('dana@example.com')).not.toBeInTheDocument()
    expect(screen.queryByTestId('export-csv')).not.toBeInTheDocument()
    expect(screen.getByTestId('roster-search')).toHaveAttribute(
      'placeholder', 'Search name, callsign, team',
    )
  })

  it('shows a staff role where the board shows one', async () => {
    /* R01 and R06 carry one Role column, and for staff it reads their plan role. The first
     * version rendered the unit role, so the faction leader read as "Player". */
    mock({ ...PAGE, players: [{ ...ROW, name: 'Chris Tan', unitRole: 'FactionLeader' }] })
    renderAt(ROUTE)

    /* Scope to the rows. The first COLUMN HEADER is the word "Player", so a check against the
       whole document fails on the header and says nothing about the role cell. */
    const rows = await screen.findByTestId('roster-rows')
    expect(within(rows).getAllByText('Faction leader').length).toBeGreaterThan(0)
    expect(within(rows).queryByText('Player')).not.toBeInTheDocument()
  })

  it('shows the tab counts from the board', async () => {
    mock(PAGE)
    renderAt(ROUTE)

    expect(await screen.findByTestId('tab-joinedByLink')).toHaveTextContent('1')
    expect(screen.getByTestId('tab-waitingApproval')).toHaveTextContent('1')
  })

  it('prints the people holding a place as "on the side", not every row (M6, #1229)', async () => {
    mock(PAGE)
    renderAt(ROUTE)

    // all is 5 (waiting, waitlisted and declined rows too); onTheSide is 2.
    expect(await screen.findByText(/2 on the side/)).toBeInTheDocument()
    expect(screen.queryByText(/5 on the side/)).not.toBeInTheDocument()
  })
})

describe('R01 column sort (#1082)', () => {
  const names = () =>
    within(screen.getByTestId('roster-rows')).getAllByRole('row').map((r) => within(r).getAllByRole('cell')[0].textContent)

  it('sorts on every column, A to Z and then Z to A, on the server', async () => {
    /* The roster comes 50 to a page, so the page asks the server for the order and shows the rows
     * as they come. Each URL below has its own reply: a click that sent the wrong query would hit
     * "Unexpected fetch" and fail here. */
    const asked: string[] = []
    const reply = (url: string, players: unknown[]) => () => {
      asked.push(url)
      return json({ ...PAGE, players })
    }
    const routes: Record<string, () => Response> = {}
    for (const key of ['callsign', 'team', 'unit', 'role', 'email']) {
      routes[`${API}?sort=${key}`] = reply(`sort=${key}`, [WAITING, ROW])
      routes[`${API}?sort=${key}&dir=desc`] = reply(`sort=${key}&dir=desc`, [ROW, WAITING])
    }
    routes[`${API}?dir=desc`] = reply('player desc', [WAITING, ROW])
    mock(PAGE, routes)
    renderAt(ROUTE)
    const user = userEvent.setup()
    await screen.findByTestId('roster-rows')
    expect(screen.getByRole('columnheader', { name: /Player/ })).toHaveAttribute('aria-sort', 'ascending')

    for (const key of ['callsign', 'team', 'unit', 'role', 'email']) {
      await user.click(screen.getByTestId(`sort-${key}`))
      await vi.waitFor(() => { expect(names()[0]).toContain('Alex Moreno') })
      const header = screen.getByTestId(`sort-${key}`).closest('th')!
      expect(header).toHaveAttribute('aria-sort', 'ascending')
      await user.click(screen.getByTestId(`sort-${key}`))
      await vi.waitFor(() => { expect(names()[0]).toContain('Dana Ruiz') })
      expect(header).toHaveAttribute('aria-sort', 'descending')
    }
    await user.click(screen.getByTestId('sort-player'))
    await user.click(screen.getByTestId('sort-player'))
    await vi.waitFor(() => { expect(asked).toContain('player desc') })

    expect(asked).toEqual([
      'sort=callsign', 'sort=callsign&dir=desc', 'sort=team', 'sort=team&dir=desc',
      'sort=unit', 'sort=unit&dir=desc', 'sort=role', 'sort=role&dir=desc',
      'sort=email', 'sort=email&dir=desc', 'player desc',
    ])
  })

  it('keeps the filter tab when it sorts', async () => {
    mock(PAGE, {
      [`${API}?tab=notAssigned`]: () => json(PAGE),
      [`${API}?tab=notAssigned&sort=team`]: () => json({ ...PAGE, players: [WAITING] }),
    })
    renderAt(ROUTE)
    const user = userEvent.setup()
    await user.click(await screen.findByTestId('tab-notAssigned'))
    await user.click(screen.getByTestId('sort-team'))
    await vi.waitFor(() => { expect(names()).toHaveLength(1) })
  })

  it('does not offer the email sort to a unit leader', async () => {
    /* The email column sorts on confirmed or not. Only staff see that state, and the server
     * refuses the sort to anyone else, so a unit leader gets no button that does nothing.
     * Control: the other columns still sort for them. */
    mock({ ...PAGE, players: [ROW] })
    renderAt(ROUTE, { overview: { ...DEFAULT_OVERVIEW, myRole: 'squadLeader' } })
    await screen.findByTestId('roster-rows')
    expect(screen.queryByTestId('sort-email')).not.toBeInTheDocument()
    expect(screen.getByRole('columnheader', { name: 'Email' })).toBeInTheDocument()
    expect(screen.getByTestId('sort-callsign')).toBeInTheDocument()
  })
})

describe('R01 paging (#1348)', () => {
  /* 132 rows, 50 to a page: three pages. Each page has its own reply, keyed on the URL, so a
   * click that sent the wrong page, or dropped the sort or the tab, hits "Unexpected fetch". */
  const people = (from: number, to: number) =>
    Array.from({ length: to - from + 1 }, (_, i) => ({ ...ROW, id: `p${from + i}`, name: `Person ${from + i}` }))
  const pageOf = (n: number, players: unknown[]) => ({ ...PAGE, players, matching: 132, page: n })
  const names = () =>
    within(screen.getByTestId('roster-rows')).getAllByRole('row').map((r) => within(r).getAllByRole('cell')[0].textContent)

  it('walks Next page and Previous page and shows the row range', async () => {
    mock(pageOf(1, people(1, 50)), {
      [`${API}?page=2`]: () => json(pageOf(2, people(51, 100))),
      [`${API}?page=3`]: () => json(pageOf(3, people(101, 132))),
    })
    renderAt(ROUTE)
    const user = userEvent.setup()

    expect(await screen.findByTestId('roster-range')).toHaveTextContent('Showing 1–50 of 132')
    expect(screen.queryByTestId('prev-page')).not.toBeInTheDocument()

    await user.click(screen.getByTestId('next-page'))
    await vi.waitFor(() => { expect(screen.getByTestId('roster-range')).toHaveTextContent('Showing 51–100 of 132') })
    expect(names()[0]).toContain('Person 51')

    await user.click(screen.getByTestId('next-page'))
    await vi.waitFor(() => { expect(screen.getByTestId('roster-range')).toHaveTextContent('Showing 101–132 of 132') })
    expect(screen.queryByTestId('next-page')).not.toBeInTheDocument()

    await user.click(screen.getByTestId('prev-page'))
    await vi.waitFor(() => { expect(screen.getByTestId('roster-range')).toHaveTextContent('Showing 51–100 of 132') })
  })

  it('shows no pager when the roster fits on one page', async () => {
    mock(PAGE)
    renderAt(ROUTE)
    await screen.findByTestId('roster-rows')
    expect(screen.queryByTestId('roster-range')).not.toBeInTheDocument()
    expect(screen.queryByTestId('next-page')).not.toBeInTheDocument()
  })

  it('keeps the tab and the sort on the next page, and a new sort returns to page 1', async () => {
    mock(pageOf(1, people(1, 50)), {
      [`${API}?tab=notAssigned`]: () => json(pageOf(1, people(1, 50))),
      [`${API}?tab=notAssigned&sort=team`]: () => json(pageOf(1, people(1, 50))),
      [`${API}?tab=notAssigned&sort=team&page=2`]: () => json(pageOf(2, people(51, 100))),
      [`${API}?tab=notAssigned&sort=team&dir=desc`]: () => json(pageOf(1, people(83, 132))),
    })
    renderAt(ROUTE)
    const user = userEvent.setup()
    await user.click(await screen.findByTestId('tab-notAssigned'))
    await user.click(screen.getByTestId('sort-team'))
    await user.click(await screen.findByTestId('next-page'))
    await vi.waitFor(() => { expect(names()[0]).toContain('Person 51') })

    await user.click(screen.getByTestId('sort-team'))
    await vi.waitFor(() => { expect(names()[0]).toContain('Person 83') })
    expect(screen.getByTestId('roster-range')).toHaveTextContent('Showing 1–50 of 132')
  })

  it('returns to page 1 when the tab or the search changes', async () => {
    mock(pageOf(1, people(1, 50)), {
      [`${API}?page=2`]: () => json(pageOf(2, people(51, 100))),
      [`${API}?tab=notAssigned`]: () => json(pageOf(1, people(1, 50))),
      [`${API}?tab=notAssigned&page=2`]: () => json(pageOf(2, people(51, 100))),
      [`${API}?tab=notAssigned&search=P`]: () => json({ ...PAGE, players: [ROW], matching: 1 }),
    })
    renderAt(ROUTE)
    const user = userEvent.setup()
    await user.click(await screen.findByTestId('next-page'))
    await vi.waitFor(() => { expect(names()[0]).toContain('Person 51') })
    await user.click(screen.getByTestId('tab-notAssigned'))
    await vi.waitFor(() => { expect(screen.getByTestId('roster-range')).toHaveTextContent('Showing 1–50 of 132') })
    await user.click(screen.getByTestId('next-page'))
    await vi.waitFor(() => { expect(names()[0]).toContain('Person 51') })
    await user.type(screen.getByTestId('roster-search'), 'P')
    await vi.waitFor(() => { expect(names()).toEqual([expect.stringContaining('Dana Ruiz')]) })
  })
})
