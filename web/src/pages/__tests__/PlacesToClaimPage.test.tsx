import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const VIEW = {
  sideName: 'Raven',
  slug: 'raven-kestrel-ridge',
  open: 2,
  claimed: 2,
  needApproval: 1,
  places: [
    { id: 'p1', name: 'Sam Patel', from: 'Facebook event', status: 'needsApproval',
      email: 'sam.p@example.com', callsign: 'PATEL', hasAccount: true },
    { id: 'p2', name: 'Rae Lin', from: 'Group text', status: 'claimedByOwnLink',
      email: 'rae.lin@example.com', callsign: null, hasAccount: true },
    { id: 'p3', name: 'Omar Haddad', from: 'Facebook event', status: 'open',
      email: null, callsign: null, hasAccount: false },
    { id: 'p4', name: 'Tom Reed', from: 'Group post', status: 'open',
      email: null, callsign: null, hasAccount: false },
  ],
}

const ROUTE = '/plans/p1/recruiting/places'
const API = 'GET /plan/api/plans/p1/recruiting/places'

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

describe('C03b: places to claim (#1002)', () => {
  it('tells the two kinds of claim apart, as the board does', async () => {
    mount()
    const rows = await screen.findByTestId('place-rows')
    expect(within(rows).getByText('Claimed, approve?')).toBeInTheDocument()
    expect(within(rows).getByText('Claimed by own link')).toBeInTheDocument()
  })

  it('shows the name, where it came from, and the email', async () => {
    mount()
    const rows = await screen.findByTestId('place-rows')
    expect(within(rows).getByText('Sam Patel')).toBeInTheDocument()
    expect(within(rows).getAllByText('Facebook event').length).toBe(2)
    expect(within(rows).getByText(/sam.p@example.com \(confirmed\)/)).toBeInTheDocument()
  })

  it('offers Approve and Not them only on a claim that is waiting', async () => {
    mount()
    const rows = await screen.findByTestId('place-rows')
    expect(within(rows).getAllByRole('button', { name: 'Approve' })).toHaveLength(1)
    expect(within(rows).getAllByRole('button', { name: 'Not them' })).toHaveLength(1)
  })

  it('approves the right place', async () => {
    const approved: string[] = []
    mount(VIEW, {
      'POST /plan/api/plans/p1/recruiting/approvals/p1': () => {
        approved.push('p1')
        return new Response(null, { status: 204 })
      },
    })
    await userEvent.click(await screen.findByRole('button', { name: 'Approve' }))
    expect(approved).toEqual(['p1'])
  })

  it('counts what the leader needs to act on', async () => {
    mount()
    const counts = await screen.findByTestId('places-counts')
    expect(counts).toHaveTextContent('4 names with no email')
    expect(counts).toHaveTextContent('2 claimed so far')
    expect(counts).toHaveTextContent('1 to approve')
  })

  it('leaves out the approval count when there is nothing to approve', async () => {
    mount({ ...VIEW, needApproval: 0 })
    expect(await screen.findByTestId('places-counts')).not.toHaveTextContent('to approve')
  })

  it('says open places do not go to Tracking', async () => {
    mount()
    expect(await screen.findByText(/Open places do not go to Tracking/)).toBeInTheDocument()
  })

  it('says so plainly when there are no names', async () => {
    mount({ ...VIEW, places: [], open: 0, claimed: 0, needApproval: 0 })
    expect(await screen.findByText(/No names waiting/)).toBeInTheDocument()
  })
  it('makes a new link for an open place and shows it once (#1228)', async () => {
    const made: string[] = []
    mount(VIEW, {
      'POST /plan/api/plans/p1/recruiting/places/p3/link': () => {
        made.push('p3')
        return json({ name: 'Omar Haddad', token: 'freshTok' })
      },
    })
    const rows = await screen.findByTestId('place-rows')
    // Only open places get the button: the two claimed rows must not.
    expect(within(rows).getAllByRole('button', { name: /New link for/ })).toHaveLength(2)
    await userEvent.click(within(rows).getByRole('button', { name: 'New link for Omar Haddad' }))
    expect(made).toEqual(['p3'])
    expect(await screen.findByTestId('claim-links')).toHaveTextContent('/plan/claim/freshTok')
  })

  it('offers a new link for a closed place too', async () => {
    mount({ ...VIEW, places: [{ ...VIEW.places[2], status: 'closed' }] })
    expect(await screen.findByRole('button', { name: 'New link for Omar Haddad' })).toBeInTheDocument()
  })
})
