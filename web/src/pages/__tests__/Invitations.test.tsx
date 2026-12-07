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
  invitedByAccountId: 'acct-9',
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
        'GET /plan/api/account/invitations': () => json({ items: [], total: 0, shown: 0 }),
      }),
    )
    renderAt('/plans')

    /* An account with no plans lands on O02, not on the list. This used to wait for the "My plans" heading,
     * which only showed while the plans were still loading (#1133). */
    expect(await screen.findByTestId('first-run')).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Invitations' })).not.toBeInTheDocument()
  })

  it('names the side, the event and who added you, and says you are not on it yet', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans': () => json(EMPTY_PLANS),
        'GET /plan/api/account/invitations': () => json({ items: [INVITE], total: 1, shown: 1 }),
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
        'GET /plan/api/account/invitations': () => json({ items: invites, total: invites.length, shown: invites.length }),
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
        'GET /plan/api/account/invitations': () => json({ items: invites, total: invites.length, shown: invites.length }),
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
        'GET /plan/api/account/invitations': () => json({ items: [INVITE], total: 1, shown: 1 }),
        'POST /plan/api/account/invitations/row-1/accept': () =>
          json({ error: 'x', reason: 'noSuchInvitation' }, 404),
      }),
    )
    renderAt('/plans')

    await userEvent.click(await screen.findByRole('button', { name: /Accept/ }))

    expect(await screen.findByText(/Nothing changed/)).toBeInTheDocument()
    expect(screen.getByText(/You were added to Harvested Company/)).toBeInTheDocument()
  })

  it('offers "decline all" only when one sender has more than one waiting', async () => {
    const two = [
      INVITE,
      { ...INVITE, eventPlayerId: 'row-2', eventName: 'OP: ALSO NOT MINE' },
    ]
    const seen: string[] = []
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans': () => json(EMPTY_PLANS),
        'GET /plan/api/account/invitations': () => json({ items: two, total: 2, shown: 2 }),
        'POST /plan/api/account/invitations/decline-all-from/acct-9': () => {
          seen.push('decline-all')
          return json({ declined: 2 })
        },
      }),
    )
    renderAt('/plans')

    const buttons = await screen.findAllByRole('button', { name: /Decline all from A Stranger/ })
    expect(buttons).toHaveLength(2)

    await userEvent.click(buttons[0])
    await waitFor(() => expect(seen).toEqual(['decline-all']))
  })

  it('does not offer "decline all" for a lone invitation', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans': () => json(EMPTY_PLANS),
        'GET /plan/api/account/invitations': () => json({ items: [INVITE], total: 1, shown: 1 }),
      }),
    )
    renderAt('/plans')

    await screen.findByText(/You were added to Harvested Company/)
    expect(screen.queryByRole('button', { name: /Decline all/ })).not.toBeInTheDocument()
  })

  it('says how many are not shown when a sender floods the list', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => json(ACCOUNT),
        'GET /plan/api/plans': () => json(EMPTY_PLANS),
        'GET /plan/api/account/invitations': () => json({ items: [INVITE], total: 9, shown: 1 }),
      }),
    )
    renderAt('/plans')

    expect(await screen.findByText(/8 more are not shown/)).toBeInTheDocument()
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
