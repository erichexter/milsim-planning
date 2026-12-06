import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { saveTokens } from '@/lib/session'

/**
 * M0 review M2: "You were added to <side> for <event>. Accept / Decline".
 *
 * Confirming an address used to claim every matching roster row on every plan, so anybody who pasted a
 * list of scraped addresses collected those people as mailable recipients the moment they confirmed for
 * an unrelated reason. Rows on a plan the person did not arrive through are now invitations, and this is
 * where they answer them.
 */

const EMPTY_PLANS = { lead: [], helpPlan: [], playIn: [] }

const INVITE = {
  eventPlayerId: 'row-1',
  planId: 'p9',
  eventName: 'OP: NOT MINE',
  sideName: 'Harvested Company',
  playerName: 'Scraped Name',
  invitedBy: 'A Stranger',
  startsOn: '2099-11-02',
}

beforeEach(() => {
  vi.restoreAllMocks()
  saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
})

describe('invitations on My plans', () => {
  it('shows nothing at all when there are none', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans': () => json(EMPTY_PLANS),
        'GET /plan/api/account/invitations': () => json([]),
      }),
    )
    renderAt('/plans')

    expect(await screen.findByRole('heading', { name: 'My plans' })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Invitations' })).not.toBeInTheDocument()
  })

  it('names the side, the event and who added you, and says you are not on it yet', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans': () => json(EMPTY_PLANS),
        'GET /plan/api/account/invitations': () => json([INVITE]),
      }),
    )
    renderAt('/plans')

    expect(await screen.findByText(/You were added to Harvested Company/)).toBeInTheDocument()
    expect(screen.getByText(/OP: NOT MINE/)).toBeInTheDocument()
    expect(screen.getByText(/by A Stranger/)).toBeInTheDocument()
    expect(screen.getByText(/not on this side until you accept/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /Accept/ })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /Decline/ })).toBeInTheDocument()
  })

  it('accepting posts accept and the card goes', async () => {
    const seen: string[] = []
    let invites = [INVITE]
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans': () => json(EMPTY_PLANS),
        'GET /plan/api/account/invitations': () => json(invites),
        'POST /plan/api/account/invitations/row-1/accept': () => {
          seen.push('accept')
          invites = []
          return new Response(null, { status: 204 })
        },
      }),
    )
    renderAt('/plans')

    await userEvent.click(await screen.findByRole('button', { name: /Accept/ }))

    await waitFor(() => expect(seen).toEqual(['accept']))
    await waitFor(() => expect(screen.queryByText(/You were added to/)).not.toBeInTheDocument())
  })

  it('declining posts decline, and says it is final', async () => {
    const seen: string[] = []
    let invites = [INVITE]
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans': () => json(EMPTY_PLANS),
        'GET /plan/api/account/invitations': () => json(invites),
        'POST /plan/api/account/invitations/row-1/decline': () => {
          seen.push('decline')
          invites = []
          return new Response(null, { status: 204 })
        },
      }),
    )
    renderAt('/plans')

    expect(await screen.findByText(/Declining is final/)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: /Decline/ }))

    await waitFor(() => expect(seen).toEqual(['decline']))
  })

  it('a refused answer says nothing changed and keeps the card', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans': () => json(EMPTY_PLANS),
        'GET /plan/api/account/invitations': () => json([INVITE]),
        'POST /plan/api/account/invitations/row-1/accept': () =>
          json({ error: 'x', reason: 'noSuchInvitation' }, 404),
      }),
    )
    renderAt('/plans')

    await userEvent.click(await screen.findByRole('button', { name: /Accept/ }))

    expect(await screen.findByText(/Nothing changed/)).toBeInTheDocument()
    expect(screen.getByText(/You were added to Harvested Company/)).toBeInTheDocument()
  })

  it('a failure to load invitations does not take the plans page down', async () => {
    // The list is an extra, not the page. Somebody with plans must still see them.
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans': () =>
          json({ lead: [], helpPlan: [], playIn: [{
            id: 'p1', eventName: 'OP: KESTREL RIDGE', sideName: 'Task Force Raven', sideColor: '#2EC4B6',
            startsOn: '2099-12-12', endsOn: '2099-12-13', fieldName: 'Kestrel Ranch',
            status: 'Recruiting', myRole: 'player',
          }] }),
        'GET /plan/api/account/invitations': () => json({ error: 'x', reason: 'serverError' }, 500),
      }),
    )
    renderAt('/plans')

    expect(await screen.findByText('Task Force Raven')).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Invitations' })).not.toBeInTheDocument()
  })
})
