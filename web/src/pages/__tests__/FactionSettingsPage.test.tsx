import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const VIEW = {
  shortName: 'Raven',
  staff: [
    {
      accountId: 'a1', displayName: 'Chris Tan', email: 'ctan@example.com',
      role: 'owner', emailConfirmed: true, addedAt: '2026-11-01T00:00:00Z',
    },
    {
      accountId: 'a2', displayName: 'Jo Park', email: 'jo.park@example.com',
      role: 'coLeader', emailConfirmed: true, addedAt: '2026-11-02T00:00:00Z',
    },
  ],
  invites: [],
}

const ROUTE = '/plans/p1/settings'
const API = 'GET /plan/api/plans/p1/staff'

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

const mount = (view: object = VIEW, extra: Record<string, (init?: RequestInit) => Response> = {}) => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({ 'GET /plan/api/account': () => json(ACCOUNT), [API]: () => json(view), ...extra }),
  )
  renderAt(ROUTE)
}

describe('S03: Faction settings, Staff (#1010)', () => {
  it('names each role the way the board does', async () => {
    mount()
    const rows = await screen.findByTestId('staff-rows')
    expect(within(rows).getByText('Faction leader (owner)')).toBeInTheDocument()
    expect(within(rows).getByText('Co-leader')).toBeInTheDocument()
    expect(within(rows).getByText('Same as the leader, except delete or transfer')).toBeInTheDocument()
  })

  it('says when an address is not confirmed', async () => {
    // A role reaches Tracking only for a confirmed email, so a leader must see who is not ready.
    mount({ ...VIEW, staff: [VIEW.staff[0], { ...VIEW.staff[1], emailConfirmed: false }] })

    const rows = await screen.findByTestId('staff-rows')
    expect(within(rows).getByText('Email not confirmed')).toBeInTheDocument()
    expect(within(rows).getByText('Email confirmed')).toBeInTheDocument()
  })

  it('draws every row of the permissions matrix', async () => {
    mount()
    const matrix = await screen.findByTestId('permissions-matrix')

    // The count is asserted, because a loop that renders nothing passes every assertion inside it.
    expect(within(matrix).getAllByRole('row')).toHaveLength(10)   // 9 rules plus the header
    expect(within(matrix).getByText('Delete the plan, transfer ownership')).toBeInTheDocument()
    expect(within(matrix).getByText('after 72 h takeover')).toBeInTheDocument()
    expect(within(matrix).getByText('Head count (Raven total)')).toBeInTheDocument()
    expect(within(matrix).getByText('✓ own account')).toBeInTheDocument()
  })

  it('sends an invitation and says so', async () => {
    mount(VIEW, {
      'POST /plan/api/plans/p1/staff/invites': () =>
        json({ id: 'i1', email: 'new@example.com', expiresAt: '2099-01-01T00:00:00Z', resent: false, emailSent: true }),
    })

    await userEvent.type(await screen.findByLabelText('Their email address'), 'new@example.com')
    await userEvent.click(screen.getByRole('button', { name: /send invitation/i }))

    expect(await screen.findByText(/Invitation sent to new@example.com/)).toBeInTheDocument()
  })

  it('says so when the invitation email could not be sent (#1225)', async () => {
    mount(VIEW, {
      'POST /plan/api/plans/p1/staff/invites': () =>
        json({ id: 'i1', email: 'new@example.com', expiresAt: '2099-01-01T00:00:00Z', resent: false, emailSent: false }),
    })

    await userEvent.type(await screen.findByLabelText('Their email address'), 'new@example.com')
    await userEvent.click(screen.getByRole('button', { name: /send invitation/i }))

    expect(await screen.findByText(/the email did not send/)).toBeInTheDocument()
    expect(screen.queryByText(/Invitation sent to new@example.com/)).not.toBeInTheDocument()
  })

  it('says a different thing when the link is re-sent', async () => {
    mount(VIEW, {
      'POST /plan/api/plans/p1/staff/invites': () =>
        json({ id: 'i1', email: 'new@example.com', expiresAt: '2099-01-01T00:00:00Z', resent: true, emailSent: true }),
    })

    await userEvent.type(await screen.findByLabelText('Their email address'), 'new@example.com')
    await userEvent.click(screen.getByRole('button', { name: /send invitation/i }))

    expect(await screen.findByText(/A new link is on its way/)).toBeInTheDocument()
  })

  it('lists invitations nobody has answered, with a way to withdraw', async () => {
    mount({
      ...VIEW,
      invites: [{ id: 'i1', email: 'waiting@example.com', createdAt: '2026-12-01T00:00:00Z', expiresAt: '2099-01-01T00:00:00Z' }],
    })

    const list = await screen.findByTestId('pending-invites')
    expect(within(list).getByText(/waiting@example.com/)).toBeInTheDocument()
    expect(within(list).getByRole('button', { name: 'Withdraw' })).toBeInTheDocument()
  })

  it('shows nothing about invitations when there are none', async () => {
    mount()
    await screen.findByTestId('staff-rows')
    expect(screen.queryByTestId('pending-invites')).not.toBeInTheDocument()
  })

  it('shows the error state rather than an empty page', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        [API]: () => json({ error: 'x', reason: 'serverError' }, 500),
      }),
    )
    renderAt(ROUTE)

    expect(await screen.findByText(/could not be loaded/i, undefined, { timeout: 5000 })).toBeInTheDocument()
  })
})

describe('S03: taking the side over (#1011)', () => {
  const NO_REQUEST = { isOpen: false, requestedBy: null, autoApproveAt: null, isMine: false }
  const OPEN = {
    isOpen: true, requestedBy: 'Jo Park',
    autoApproveAt: '2099-12-09T18:00:00Z', isMine: false,
  }

  const mountWith = (
    takeover: object,
    me = 'jo.park@example.com',
    extra: Record<string, (init?: RequestInit) => Response> = {},
  ) => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json({ ...ACCOUNT, email: me }),
        [API]: () => json(VIEW),
        'GET /plan/api/plans/p1/staff/takeover': () => json(takeover),
        ...extra,
      }),
    )
    renderAt(ROUTE)
  }

  it('states the rule whether or not anybody has asked', async () => {
    // It is the rule. A leader should read it before it matters, not only once it does.
    mountWith(NO_REQUEST)
    expect(await screen.findByText(/with no answer in\s+72 hours/)).toBeInTheDocument()
  })

  it('offers a co-leader the ask', async () => {
    mountWith(NO_REQUEST, 'jo.park@example.com')   // Jo is the co-leader in VIEW
    expect(await screen.findByRole('button', { name: 'Ask to take over' })).toBeInTheDocument()
  })

  it('does not offer the ask to the leader, who already has the side', async () => {
    /* A separate test, not a second render in the one above: rendering twice leaves both trees
     * in the document, and the assertion then reads the first one. */
    mountWith(NO_REQUEST, 'ctan@example.com')      // Chris is the owner
    await screen.findByTestId('takeover')
    expect(screen.queryByRole('button', { name: 'Ask to take over' })).not.toBeInTheDocument()
  })

  it('tells the leader who asked and when it happens', async () => {
    mountWith(OPEN, 'ctan@example.com')
    const line = await screen.findByTestId('takeover-open')
    expect(line).toHaveTextContent('Jo Park')
    expect(line).toHaveTextContent(/Without an answer it happens on/)
    expect(screen.getByRole('button', { name: 'No, I am still here' })).toBeInTheDocument()
  })

  it('lets the co-leader who asked withdraw', async () => {
    mountWith({ ...OPEN, isMine: true }, 'jo.park@example.com')
    expect(await screen.findByRole('button', { name: 'Withdraw my request' })).toBeInTheDocument()
    // And they are not offered the ask twice.
    expect(screen.queryByRole('button', { name: 'Ask to take over' })).not.toBeInTheDocument()
  })

  it('does not offer the leader a withdraw for somebody else\'s request', async () => {
    mountWith(OPEN, 'ctan@example.com')
    await screen.findByTestId('takeover-open')
    expect(screen.queryByRole('button', { name: 'Withdraw my request' })).not.toBeInTheDocument()
  })
})
