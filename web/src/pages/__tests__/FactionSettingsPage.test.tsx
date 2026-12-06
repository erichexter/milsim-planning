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
        json({ id: 'i1', email: 'new@example.com', token: 't', expiresAt: '2099-01-01T00:00:00Z', resent: false }),
    })

    await userEvent.type(await screen.findByLabelText('Their email address'), 'new@example.com')
    await userEvent.click(screen.getByRole('button', { name: /send invitation/i }))

    expect(await screen.findByText(/Invitation sent to new@example.com/)).toBeInTheDocument()
  })

  it('says a different thing when the link is re-sent', async () => {
    mount(VIEW, {
      'POST /plan/api/plans/p1/staff/invites': () =>
        json({ id: 'i1', email: 'new@example.com', token: 't2', expiresAt: '2099-01-01T00:00:00Z', resent: true }),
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
