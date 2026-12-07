import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

const INVITE = {
  invitedBy: 'BARON',
  sideName: 'Task Force Raven',
  shortName: 'Raven',
  eventName: 'OP: KESTREL RIDGE',
  startsOn: '2099-12-12',
  endsOn: '2099-12-13',
  fieldName: 'Kestrel Ranch',
  email: ACCOUNT.email,
  expiresAt: new Date(Date.now() + 14 * 86_400_000).toISOString(),
}

const ROUTE = '/staff-invite/tok123'
const API = 'GET /plan/api/staff-invites/tok123'

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

const mount = (invite = INVITE, account: object = { ...ACCOUNT, emailConfirmed: true }) => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      'GET /plan/api/account': () => json(account),
      [API]: () => json(invite),
      'POST /plan/api/staff-invites/tok123/accept': () => json({ planId: 'p1' }),
      'POST /plan/api/staff-invites/tok123/decline': () => json({ planId: 'p1' }),
      'GET /plan/api/plans': () => json({
        lead: [],
        playIn: [],
        // Accepting makes the person a co-leader, so My plans has a side to list. An empty list would
        // show O02, and the "My plans" heading only ever showed during the load (#1133).
        helpPlan: [{
          id: 'p1', eventName: 'OP: KESTREL RIDGE', sideName: 'Task Force Raven', sideColor: '#2EC4B6', shortName: 'Raven',
          startsOn: '2099-12-12', endsOn: '2099-12-13', fieldName: 'Kestrel Ranch', status: 'Recruiting', myRole: 'coLeader',
          cap: null, onTheSide: 0, readiness: null,
        }],
      }),
    }),
  )
  renderAt(ROUTE)
}

describe('A05: the co-leader invitation (#1010)', () => {
  it('says who is asking and for which side', async () => {
    mount()
    expect(await screen.findByTestId('invite-heading')).toHaveTextContent(
      'BARON asks you to co-lead Task Force Raven',
    )
    expect(screen.getByText(/OP: KESTREL RIDGE/)).toBeInTheDocument()
  })

  it('lists what a co-leader can do, in the side\'s short name', async () => {
    mount()
    expect(await screen.findByText(/Manage Raven's recruiting, roster and units/)).toBeInTheDocument()
    expect(screen.getByText(/Send Raven to Tracking, with your own account/)).toBeInTheDocument()
    expect(screen.getByText(/Take over Raven if BARON is silent for 72 hours/)).toBeInTheDocument()
  })

  it('accepts when the account matches and the email is confirmed', async () => {
    mount()
    const accept = await screen.findByRole('button', { name: 'Confirm and accept' })
    expect(accept).toBeEnabled()
    await userEvent.click(accept)
    expect(await screen.findByRole('heading', { name: 'My plans' })).toBeInTheDocument()
  })

  it('refuses a different account, and says which address to use', async () => {
    /* The board puts "Not you? Switch account" here because a forwarded link opened by whoever is
     * signed in would put the wrong person on the side. */
    mount({ ...INVITE, email: 'someone.else@example.com' })

    expect(await screen.findByText(/sent to someone.else@example.com/i)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Confirm and accept' })).toBeDisabled()
  })

  it('asks for a confirmed email before accepting', async () => {
    mount(INVITE, { ...ACCOUNT, emailConfirmed: false })

    expect(await screen.findByText(/Confirm your email first/i)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Confirm and accept' })).toBeDisabled()
  })

  it('lets a confirmed, matching account decline', async () => {
    mount()
    const decline = await screen.findByRole('button', { name: 'Decline' })
    expect(decline).toBeEnabled()
  })

  it('says plainly when the link is dead', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        [API]: () => json({ error: 'x', reason: 'inviteUnavailable' }, 404),
      }),
    )
    renderAt(ROUTE)

    expect(
      await screen.findByRole('heading', { name: /does not work any more/i }, { timeout: 5000 }),
    ).toBeInTheDocument()
  })
})

describe('the signed-in line', () => {
  it('shows the name and the address when there is a name', async () => {
    mount(INVITE, { ...ACCOUNT, emailConfirmed: true, displayName: 'Jo Park' })
    expect(await screen.findByText(/Signed in as Jo Park \(/)).toBeInTheDocument()
  })

  it('shows the address once when there is no name', async () => {
    // A new account has no display name, and printing it twice reads as a bug.
    mount(INVITE, { ...ACCOUNT, emailConfirmed: true, displayName: null })
    const line = await screen.findByText(/^Signed in as /)
    const shown = (line.textContent ?? '').match(new RegExp(ACCOUNT.email, 'g')) ?? []
    expect(shown).toHaveLength(1)
  })
})
