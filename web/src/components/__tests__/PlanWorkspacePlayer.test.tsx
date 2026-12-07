import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import { ACCOUNT, DEFAULT_OVERVIEW, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

/**
 * #1245: a plain player could open no plan page. The shell loaded the staff overview, the API answered
 * 403, and the player saw "The plan could not be loaded". These tests sign in as a PLAYER (no overview in
 * the cache) and open the plan the way the CM1 group text links to it.
 */
const API = '/plan/api/plans/p1'

const PLAYER_VIEW = {
  ...DEFAULT_OVERVIEW, planId: 'p1', myRole: 'player', myCallsign: 'SPARROW',
  counts: { signedUp: 0, cap: 200, inASquad: 0, notAssigned: 0, changeRequestsWaiting: 0, daysToEvent: null },
  leaders: [], leaderTotal: 0, activity: [], readiness: [],
}
const HOME = {
  sideName: 'Task Force Raven', shortName: 'Raven', eventName: 'OP: KESTREL RIDGE', startsOn: '2099-12-12', endsOn: '2099-12-13',
  startsAtTime: '09:00:00', gateOpensAtTime: '06:30:00', gateOpensAt: '2099-12-12T12:30:00+00:00', status: 'Recruiting',
  name: 'Sam Patel', callsign: 'SPARROW', role: 'Player', unitRole: 'Player', platoonName: null, squadName: '1-1 Viper',
  platoonLeader: null, factionLeader: 'BARON', squad: [], nets: [], announcements: [], changeRequestPending: false,
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

function mount(path: string, overviewStatus = 403) {
  const spy = vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/plans': () => json({ lead: [], helpPlan: [], playIn: [] }),
      [`GET ${API}/overview/player`]: () => json(PLAYER_VIEW),
      // What the real API does to a plain player. A test that reaches it has re-introduced the bug.
      [`GET ${API}/overview`]: () => json({ title: 'Forbidden' }, overviewStatus),
      [`GET ${API}/my-home`]: () => json(HOME),
    }),
  )
  renderAt(path, { overview: null })
  return spy
}

describe('the workspace shell for a plain player (#1245)', () => {
  it('opens the plan index as the player home, without the staff overview', async () => {
    const spy = mount('/plans/p1')
    expect(await screen.findByTestId('unit-card')).toBeInTheDocument()
    expect(screen.queryByText('The plan could not be loaded.')).not.toBeInTheDocument()
    const urls = spy.mock.calls.map((c) => String(c[0]))
    expect(urls.some((u) => u.endsWith(`${API}/overview`))).toBe(false)
  })

  it('draws the player\'s own sections and none of the staff rows', async () => {
    mount('/plans/p1/home')
    await screen.findByTestId('unit-card')
    const nav = screen.getAllByRole('complementary')[0]
    for (const label of ['My place', 'Briefing', 'Map', 'Radio', 'Announcements'])
      expect(within(nav).getByRole('link', { name: label })).toBeInTheDocument()
    for (const label of ['Recruiting', 'Roster', 'Send to Tracking', 'Faction settings'])
      expect(within(nav).queryByRole('link', { name: label })).not.toBeInTheDocument()
  })

  it('still loads the staff overview for a unit leader (the control)', async () => {
    const spy = vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans': () => json({ lead: [], helpPlan: [], playIn: [] }),
        [`GET ${API}/overview/player`]: () => json({ ...PLAYER_VIEW, myRole: 'squadLeader' }),
        [`GET ${API}/overview`]: () => json({ ...DEFAULT_OVERVIEW, planId: 'p1', myRole: 'squadLeader' }),
      }),
    )
    renderAt('/plans/p1', { overview: null })
    expect(await screen.findByTestId('overview')).toBeInTheDocument()
    expect(spy.mock.calls.some((c) => String(c[0]).endsWith(`${API}/overview`))).toBe(true)
  })
})
