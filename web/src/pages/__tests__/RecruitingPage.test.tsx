import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const VIEW = {
  sideName: 'Raven',
  slug: 'raven-kestrel-ridge',
  isOpen: true,
  closesAt: '2099-12-10T23:59:00+00:00',
  openCount: 612,
  onTheSide: 164,
  waitingForApproval: 2,
  waitlisted: 0,
  placesToClaim: 17,
  cap: 200,
  waitlistWhenFull: true,
  approveOffListJoins: true,
}

const ROUTE = '/plans/p1/recruiting'
const API = 'GET /plan/api/plans/p1/recruiting'

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

describe('Recruiting E04 (#1003)', () => {
  it('says when the close time follows the event dates (#1232)', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({ 'GET /plan/api/account': () => json(ACCOUNT), [API]: () => json({ ...VIEW, closesFollowsEvent: true }) }),
    )
    renderAt(ROUTE)
    expect(await screen.findByTestId('recruiting-counts')).toHaveTextContent('follows the event dates')
  })

  it('does not say it when the leader set the time by hand (#1232)', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({ 'GET /plan/api/account': () => json(ACCOUNT), [API]: () => json(VIEW) }),
    )
    renderAt(ROUTE)
    expect(await screen.findByTestId('recruiting-counts')).not.toHaveTextContent('follows the event dates')
  })

  it('shows the counts the board shows', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({ 'GET /plan/api/account': () => json(ACCOUNT), [API]: () => json(VIEW) }),
    )
    renderAt(ROUTE)

    const counts = await screen.findByTestId('recruiting-counts')
    expect(counts).toHaveTextContent('164 on Raven')
    expect(counts).toHaveTextContent('2 link joins waiting for approval')
    expect(counts).toHaveTextContent('17 places to claim')
  })

  it('shows the join link and the cap', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({ 'GET /plan/api/account': () => json(ACCOUNT), [API]: () => json(VIEW) }),
    )
    renderAt(ROUTE)

    expect(await screen.findByTestId('join-link')).toHaveTextContent('raven-kestrel-ridge')
    expect(await screen.findByTestId('places-count')).toHaveTextContent('164')
    expect(await screen.findByTestId('places-count')).toHaveTextContent('200')
  })

  it('says one join, not joins, when exactly one is waiting', async () => {
    // A leader reads this line twenty times a day. "1 link joins" is the kind of thing they notice.
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        [API]: () => json({ ...VIEW, waitingForApproval: 1 }),
      }),
    )
    renderAt(ROUTE)

    expect(await screen.findByTestId('recruiting-counts')).toHaveTextContent('1 link join waiting')
  })

  it('leaves out a count that is zero', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        [API]: () => json({ ...VIEW, waitingForApproval: 0, placesToClaim: 0 }),
      }),
    )
    renderAt(ROUTE)

    const counts = await screen.findByTestId('recruiting-counts')
    expect(counts).toHaveTextContent('164 on Raven')
    expect(counts).not.toHaveTextContent('waiting for approval')
    expect(counts).not.toHaveTextContent('places to claim')
  })

  it('offers to make the link when there is none', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        [API]: () => json({ ...VIEW, slug: null, isOpen: false, openCount: 0 }),
      }),
    )
    renderAt(ROUTE)

    expect(await screen.findByRole('button', { name: /make the link/i })).toBeInTheDocument()
    expect(screen.queryByTestId('join-link')).not.toBeInTheDocument()
  })

  it('turning approval off sends only that field', async () => {
    const sent: unknown[] = []
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        [API]: () => json(VIEW),
        'PATCH /plan/api/plans/p1/recruiting/settings': (init) => {
          sent.push(JSON.parse(String(init?.body)))
          return json({ ...VIEW, approveOffListJoins: false })
        },
      }),
    )
    renderAt(ROUTE)

    const box = await screen.findByRole('checkbox', { name: /approve link joins/i })
    expect(box).toBeChecked()
    await userEvent.click(box)

    expect(sent).toEqual([{ approveOffListJoins: false }])
  })

  it('shows the error state rather than an empty page', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        [API]: () => json({ error: 'x', reason: 'serverError' }, 500),
      }),
    )
    renderAt(ROUTE)

    /* The timeout covers the one retry a 500 gets (see makeQueryClient). Without it the assertion
     * runs while the query is still retrying and fails for the wrong reason. */
    expect(await screen.findByText(/could not be loaded/i, undefined, { timeout: 5000 })).toBeInTheDocument()
  })
})

describe('O01: the cap on a row I lead (#1003)', () => {
  const PLAN = {
    id: 'p1', eventName: 'OP: KESTREL RIDGE', sideName: 'Task Force Raven', shortName: 'Raven', sideColor: '#2EC4B6',
    startsOn: '2099-12-12', endsOn: '2099-12-13', fieldName: 'Kestrel Ranch', status: 'Recruiting',
    myRole: 'owner', onTheSide: 164, cap: 200,
  }
  const plans = (p: object) => ({ lead: [p], helpPlan: [], playIn: [] })

  const mount = (p: object) => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({ 'GET /plan/api/account': () => json(ACCOUNT), 'GET /plan/api/plans': () => json(plans(p)) }),
    )
    renderAt('/plans')
  }

  it('draws "164 / 200 on Task Force Raven"', async () => {
    mount(PLAN)
    expect(await screen.findByTestId('plan-cap')).toHaveTextContent('164 / 200 on Raven')
  })

  it('shows nothing when the side has no cap', async () => {
    // "164 / —" reads as a missing number rather than a deliberate one.
    mount({ ...PLAN, cap: null })
    expect(await screen.findByText('Task Force Raven')).toBeInTheDocument()
    expect(screen.queryByTestId('plan-cap')).not.toBeInTheDocument()
  })

  it('is not on a row where I only play', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans': () => json({ lead: [], helpPlan: [], playIn: [{ ...PLAN, myRole: 'player' }] }),
      }),
    )
    renderAt('/plans')
    expect(await screen.findByText('Task Force Raven')).toBeInTheDocument()
    expect(screen.queryByTestId('plan-cap')).not.toBeInTheDocument()
  })
})
