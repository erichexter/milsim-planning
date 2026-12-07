import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const RAVEN = {
  id: 'p1', eventName: 'OP: KESTREL RIDGE', sideName: 'Task Force Raven', sideColor: '#2EC4B6',
  startsOn: '2099-12-12', endsOn: '2099-12-13', fieldName: 'Kestrel Ranch', status: 'Recruiting', myRole: 'owner',
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

describe('My plans: O04 loading, O05 error, the list', () => {
  it('O04: shows skeletons while loading', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({ 'GET /plan/api/account': () => json(ACCOUNT), 'GET /plan/api/plans': () => new Promise(() => {}) }),
    )
    renderAt('/plans')
    expect(await screen.findByLabelText('Loading your plans')).toBeInTheDocument()
    // The heading waits for the account (#1133): it says this account has plans, so O04 is right.
    expect(await screen.findByRole('heading', { name: 'My plans' })).toBeInTheDocument()
    expect(screen.getByLabelText('Loading your plans')).toBeInTheDocument()
  })

  /* #1133: while the plans query is held open, the account decides what the page draws. */
  it('a new account sees O02 while the plans load, with no heading and no tabs (#1133)', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json({ ...ACCOUNT, hasAnyPlan: false }),
        'GET /plan/api/plans': () => new Promise(() => {}),
      }),
    )
    renderAt('/plans')
    expect(await screen.findByTestId('first-run')).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'My plans' })).not.toBeInTheDocument()
    expect(screen.queryByRole('tablist')).not.toBeInTheDocument()
    expect(screen.queryByLabelText('Loading your plans')).not.toBeInTheDocument()
  })

  it('draws no heading and no tabs while neither the account nor the plans have answered (#1133)', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => new Promise(() => {}),
        'GET /plan/api/plans': () => new Promise(() => {}),
      }),
    )
    renderAt('/plans')
    expect(await screen.findByLabelText('Loading your plans')).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'My plans' })).not.toBeInTheDocument()
    expect(screen.queryByRole('tablist')).not.toBeInTheDocument()
    expect(screen.queryByTestId('first-run')).not.toBeInTheDocument()
  })

  /* #1197: a person WITH plans must see the heading and never O02, whichever request answers first.
   * Each test holds one request open, lets the other answer, checks the screen, then releases the
   * first. The account says hasAnyPlan false in the third test, as a stale or wrong hint would. */
  const deferred = <T,>() => {
    let resolve!: (v: T) => void
    const promise = new Promise<T>((r) => (resolve = r))
    return { promise, resolve }
  }
  const LIST = { lead: [], helpPlan: [], playIn: [{ ...RAVEN, myRole: 'player' }] }

  it('plans answer first: the heading shows and O02 never does (#1197)', async () => {
    const account = deferred<Response>()
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({ 'GET /plan/api/account': () => account.promise, 'GET /plan/api/plans': () => json(LIST) }),
    )
    renderAt('/plans')
    expect(await screen.findByRole('heading', { name: 'My plans' })).toBeInTheDocument()
    expect(await screen.findByText('Task Force Raven')).toBeInTheDocument()
    expect(screen.queryByTestId('first-run')).not.toBeInTheDocument()
    account.resolve(json(ACCOUNT))
    expect(await screen.findByRole('heading', { name: 'My plans' })).toBeInTheDocument()
    expect(screen.queryByTestId('first-run')).not.toBeInTheDocument()
  })

  it('account answers first: the heading shows once the plans arrive, and O02 never does (#1197)', async () => {
    const plans = deferred<Response>()
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({ 'GET /plan/api/account': () => json(ACCOUNT), 'GET /plan/api/plans': () => plans.promise }),
    )
    renderAt('/plans')
    expect(await screen.findByRole('heading', { name: 'My plans' })).toBeInTheDocument()
    expect(screen.queryByTestId('first-run')).not.toBeInTheDocument()
    plans.resolve(json(LIST))
    expect(await screen.findByText('Task Force Raven')).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'My plans' })).toBeInTheDocument()
    expect(screen.queryByTestId('first-run')).not.toBeInTheDocument()
  })

  it('account says no plans, then the plans arrive with one: the plans win and the heading shows (#1197)', async () => {
    const plans = deferred<Response>()
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json({ ...ACCOUNT, hasAnyPlan: false }),
        'GET /plan/api/plans': () => plans.promise,
      }),
    )
    renderAt('/plans')
    expect(await screen.findByTestId('first-run')).toBeInTheDocument()
    plans.resolve(json(LIST))
    expect(await screen.findByRole('heading', { name: 'My plans' })).toBeInTheDocument()
    expect(screen.queryByTestId('first-run')).not.toBeInTheDocument()
  })

  it('O05: says nothing changed, shows the error id, and Try again reloads', async () => {
    let calls = 0
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans': () => {
          calls++
          return calls <= 2
            ? json({ error: 'x', reason: 'serverError', errorId: '7f3a-91c2' }, 500)
            : json({ lead: [RAVEN], helpPlan: [], playIn: [] })
        },
      }),
    )
    renderAt('/plans')
    expect(await screen.findByRole('heading', { name: 'Your plans did not load' }, { timeout: 5000 })).toBeInTheDocument()
    expect(screen.getByText(/nothing was changed/)).toBeInTheDocument()
    expect(screen.getByText('Error id 7f3a-91c2 · tell support this id if it keeps happening.')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Try again' }))
    expect(await screen.findByText('Task Force Raven')).toBeInTheDocument()
  })

  it('groups sides I lead, help plan and play in', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans': () =>
          json({ lead: [RAVEN], helpPlan: [{ ...RAVEN, id: 'p2', sideName: 'Viper Company', myRole: 'coLeader' }], playIn: [] }),
      }),
    )
    renderAt('/plans')
    /* The count is part of the heading on O01 and O03 ("SIDES I LEAD · 2"), so it is asserted
     * rather than matched around. A heading that lost its count would otherwise still pass. */
    expect(await screen.findByRole('heading', { name: 'Sides I lead · 1' })).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Sides I help plan · 1' })).toBeInTheDocument()
    expect(screen.queryByText('I play in')).not.toBeInTheDocument()
    expect(screen.getAllByText(/OP: KESTREL RIDGE · Dec 12–13, 2099 · Kestrel Ranch/)).toHaveLength(2)
  })

  it('draws the readiness on a side I lead, in one wording, and on no other row (#1050)', async () => {
    const ready = { requiredTotal: 8, requiredReady: 8, toLookAt: 2, text: 'Ready · 2 to look at' }
    const notYet = { requiredTotal: 7, requiredReady: 1, toLookAt: 0, text: '1 of 7 ready' }
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans': () =>
          json({
            lead: [{ ...RAVEN, readiness: ready }, { ...RAVEN, id: 'p3', startsOn: '2099-12-20', endsOn: '2099-12-21', readiness: notYet }],
            helpPlan: [{ ...RAVEN, id: 'p2', sideName: 'Viper Company', myRole: 'coLeader', readiness: null }],
            playIn: [],
          }),
      }),
    )
    renderAt('/plans')
    const texts = await screen.findAllByTestId('readiness-text')
    expect(texts.map((t) => t.textContent)).toEqual(['Ready · 2 to look at', '1 of 7 ready'])
    // The bar says it too, for a screen reader: required rows that are ready, of all of them.
    const bars = screen.getAllByRole('progressbar', { name: 'Ready to send' })
    expect(bars.map((b) => [b.getAttribute('aria-valuenow'), b.getAttribute('aria-valuemax')])).toEqual([['8', '8'], ['1', '7']])
    // The side I only help with has none: a co-leader's row is not theirs to send.
    expect(screen.getAllByTestId('readiness')).toHaveLength(2)
  })

  it('a signed-out visitor is sent to sign in', async () => {
    localStorage.clear()
    const { router } = renderAt('/plans')
    expect(await screen.findByRole('heading', { name: 'Sign in to BLUFOR' })).toBeInTheDocument()
    expect(router.state.location.search).toContain('next=%2Fplans')
  })
})
