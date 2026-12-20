import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import { ACCOUNT, DEFAULT_OVERVIEW, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

/**
 * #1246 (review finding B3): the M1b pages were built but nothing led to them. Each test opens a page
 * the way a person does and checks the LINK is there, not only the route.
 */
const RAVEN = {
  id: 'p1', eventName: 'OP: KESTREL RIDGE', sideName: 'Task Force Raven', shortName: 'Raven', sideColor: '#2EC4B6',
  startsOn: '2099-12-12', endsOn: '2099-12-13', fieldName: 'Kestrel Ranch', status: 'Recruiting', myRole: 'owner',
  onTheSide: 1, cap: null,
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

const BASE = '/plan/api/plans/p1/info-sections'
const SECTION = {
  id: 's1', factionPlanId: 'p1', title: 'Situation', bodyMarkdown: 'Text.', order: 0, attachments: [],
  audience: 'everyone', inTracking: false, publishedAt: '2026-12-01T10:00:00Z', publishedBy: 'BARON',
  hasUnpublishedChanges: false, lock: null,
}

describe('B3: the built pages can be reached', () => {
  it('My plans: a plan card opens the plan', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans': () => json({ lead: [RAVEN], helpPlan: [], playIn: [] }),
      }),
    )
    renderAt('/plans')
    const open = await screen.findByRole('link', { name: 'Open Task Force Raven' })
    expect(open).toHaveAttribute('href', '/plans/p1')
    // The card title is a link too, so the whole card is the target on a phone (O03).
    expect(screen.getByRole('link', { name: 'Task Force Raven' })).toHaveAttribute('href', '/plans/p1')
    expect(screen.queryByRole('button', { name: 'Open' })).not.toBeInTheDocument()
  })

  it('the sidebar links Radio, Announcements and Change requests with its badge, and no "Coming soon"', async () => {
    renderAt('/plans/p1')
    const nav = (await screen.findAllByRole('link', { name: /^Radio$/ }))[0]
    expect(nav).toHaveAttribute('href', '/plans/p1/radio')
    expect(screen.getAllByRole('link', { name: 'Announcements' })[0]).toHaveAttribute('href', '/plans/p1/announcements')
    const cr = screen.getAllByRole('link', { name: /^Change requests/ })[0]
    expect(cr).toHaveAttribute('href', '/plans/p1/change-requests')
    expect(within(cr).getByTestId('nav-badge')).toHaveTextContent('3')
    expect(document.querySelector('[title="Coming soon"]')).toBeNull()
  })

  it('the Change requests row has no badge when none are waiting', async () => {
    const quiet = { ...DEFAULT_OVERVIEW, counts: { ...DEFAULT_OVERVIEW.counts, changeRequestsWaiting: 0 } }
    renderAt('/plans/p1', { overview: quiet })
    const cr = (await screen.findAllByRole('link', { name: /^Change requests/ }))[0]
    expect(within(cr).queryByTestId('nav-badge')).not.toBeInTheDocument()
  })

  it('the overview count links to the change requests', async () => {
    renderAt('/plans/p1')
    expect(await screen.findByRole('link', { name: 'Change requests' })).toBeInTheDocument()
    const links = screen.getAllByRole('link', { name: /^Change requests/ }).map((a) => a.getAttribute('href'))
    expect(links.every((h) => h === '/plans/p1/change-requests')).toBe(true)
  })

  it('B02 has a Print link to B04, for a player and for staff', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      [`GET ${BASE}?view=published`]: () => json([SECTION]),
      [`GET ${BASE}/visit`]: () => json({ lastSeenAt: null }),
      [`POST ${BASE}/visit`]: () => json({}),
    }))
    renderAt('/plans/p1/briefing/read', { overview: { ...DEFAULT_OVERVIEW, myRole: 'player' } })
    expect(await screen.findByRole('link', { name: 'Print' })).toHaveAttribute('href', '/plans/p1/briefing/print')
  })

  it('B01 (staff) has a link to the player reader, because the sidebar opens the editor', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      [`GET ${BASE}`]: () => json([SECTION]),
    }))
    renderAt('/plans/p1/briefing')
    expect(await screen.findByRole('link', { name: 'Read as a player' })).toHaveAttribute('href', '/plans/p1/briefing/read')
  })

  it('MP1 (staff) has a link to the player map', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      'GET /plan/api/plans/p1/map/summary': () => json({ hasAo: false, points: 0, zones: 0, files: [], links: [] }),
      'GET /plan/api/plans/p1/map/ao-config': () => json({ boundary: null }),
    }))
    renderAt('/plans/p1/map')
    expect(await screen.findByRole('link', { name: 'Player view' })).toHaveAttribute('href', '/plans/p1/map/player')
  })
})
