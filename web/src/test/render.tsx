import { render } from '@testing-library/react'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { QueryClientProvider } from '@tanstack/react-query'
import { makeQueryClient, routes } from '@/routes'

/**
 * A default faction overview for the workspace shell (#1009). Every plan sub-page now renders inside
 * PlanWorkspace, which loads this. A test that only cares about its own page would otherwise have to
 * mock the overview endpoint, so renderAt seeds this into the cache. The reader is an owner, so the
 * RequireStaff guard passes; a test that needs another role passes its own overview.
 */
export const DEFAULT_OVERVIEW = {
  planId: 'p1',
  myRole: 'owner',
  myCallsign: null,
  facts: {
    eventName: 'OP: KESTREL RIDGE',
    sideName: 'Task Force Raven',
    shortName: 'Raven',
    sideColor: '#2EC4B6',
    status: 'Recruiting',
    opforName: 'OPFOR',
    startsOn: '2026-12-12',
    endsOn: '2026-12-13',
    fieldName: 'Kestrel Ranch',
    eventSiteUrl: null,
    joinSlug: 'raven-kestrel-ridge',
    gateOpensAtTime: '06:30:00',
    startsAtTime: '09:00:00',
    endsAtTime: '13:00:00',
    timeZone: 'America/Chicago',
  },
  counts: { signedUp: 164, cap: 200, inASquad: 138, notAssigned: 26, changeRequestsWaiting: 3, daysToEvent: 7 },
  leaders: [{ accountId: '1', name: 'Chris Tan', callsign: 'BARON', roleLabel: 'Faction leader' }],
  leaderTotal: 1,
  activity: [],
  readiness: [],
  sendAvailable: false,
}

/**
 * Renders the real route table at `path`, like the browser does under /plan.
 *
 * For a plan sub-route (`/plans/:id/...`) it seeds the plan's overview into the cache so the workspace
 * shell renders without a mocked overview request. Pass `overview` to use another one (for a different
 * role, counts, or the no-access card), or `overview: null` to leave the cache empty and mock the
 * request the page makes itself.
 */
export function renderAt(path: string, opts: { overview?: object | null } = {}) {
  const router = createMemoryRouter(routes, { initialEntries: [path] })
  const client = makeQueryClient()

  const planMatch = path.match(/^\/plans\/([^/]+)/)
  if (planMatch && planMatch[1] !== 'new' && opts.overview !== null) {
    const id = planMatch[1]
    const overview = opts.overview ?? { ...DEFAULT_OVERVIEW, planId: id }
    client.setQueryData(['overview', id], overview)
    // The shell asks for its small view first (#1245); seed it with the same object so a test needs one mock.
    client.setQueryData(['overview-shell', id], overview)
  }

  const utils = render(
    <QueryClientProvider client={client}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  )
  return { ...utils, router, client }
}

export const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

export const ACCOUNT = {
  id: '11111111-1111-4111-8111-111111111111',
  email: 'ctan@example.com',
  displayName: 'Chris Tan',
  emailConfirmed: true,
  emailConfirmedAt: '2026-12-01T00:00:00Z',
  createdAt: '2026-04-01T00:00:00Z',
  via: 'web',
  hasAnyPlan: true,
}

/** A fetch stub that answers by URL; unknown URLs fail the test loudly. */
export function routeFetch(table: Record<string, (init?: RequestInit) => Response | Promise<Response>>) {
  return async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.pathname : input.url
    const key = `${(init?.method ?? 'GET').toUpperCase()} ${url}`
    const handler = table[key]
    if (!handler) throw new Error(`Unexpected fetch: ${key}`)
    return handler(init)
  }
}
