import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { clearSession } from '@/lib/session'

/*
 * #1382: a new player joins by link (P01), confirms the email (P02b), and the join finishes. The name,
 * callsign and team typed on P01 must be in the join call that the confirm page makes. Before the fix the
 * confirm page sent `{}`, and the roster row got the email as the name and no callsign.
 *
 * One test, two real pages, one router: the form, the 403 refusal, the redirect, the code, the second call.
 */
const SLUG = 'raven-kestrel-ridge'
const VIEW = {
  sideName: 'Task Force Raven', eventName: 'OP: KESTREL RIDGE', startsOn: '2099-04-18', endsOn: '2099-04-19',
  isOpen: true, placesLeft: 36, waitlistWhenFull: true, shortName: 'Raven', invitedBy: 'BARON', about: null,
  fieldName: null, ticketUrl: null, cap: 200, taken: 164, closesAt: null, approveOffListJoins: true,
}
const PENDING = { confirmed: false, email: 'wolf.foxtrot@example.com', confirmedAt: null, codeSentAt: 'x', codeExpiresAt: 'y' }

beforeEach(() => {
  vi.restoreAllMocks()
  clearSession()
  sessionStorage.clear()
})

function routes(joins: unknown[]) {
  let signedIn = false
  return routeFetch({
    'GET /plan/api/account': () => (signedIn ? json({ ...ACCOUNT, emailConfirmed: false }) : new Response(null, { status: 401 })),
    [`GET /plan/api/join/${SLUG}`]: () => json(VIEW),
    [`GET /plan/api/join/${SLUG}/me`]: () => new Response(null, { status: 401 }),
    'POST /airsoft-api/auth/enter': () => {
      signedIn = true
      return json({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600, created: true })
    },
    [`POST /plan/api/join/${SLUG}`]: (init) => {
      joins.push(JSON.parse((init?.body as string | undefined) ?? 'null'))
      /* The first call is before the code: the #990 gate refuses it, which is correct. */
      return joins.length === 1
        ? json({ error: 'Confirm your email first.', reason: 'emailNotConfirmed' }, 403)
        : json({ planId: 'p1', status: 'WaitingForApproval', alreadyOnTheList: false })
    },
    'GET /plan/api/account/email-confirmation': () => json(PENDING),
    'POST /plan/api/account/email-confirmation/verify': () => json({ ...PENDING, confirmed: true }),
    'GET /plan/api/plans': () => json({ lead: [], helpPlan: [], playIn: [] }),
  })
}

async function fillAndContinue(team: string) {
  renderAt(`/join/${SLUG}`)
  await userEvent.type(await screen.findByLabelText('Email'), 'wolf.foxtrot@example.com')
  await userEvent.type(screen.getByLabelText('Password'), 'correct horse battery')
  await userEvent.type(screen.getByLabelText(/Name/), 'Wolf Foxtrot')
  await userEvent.type(screen.getByLabelText(/Callsign/), 'WFOX')
  if (team) await userEvent.type(screen.getByLabelText(/Team/), team)
  await userEvent.click(screen.getByRole('button', { name: /Continue: confirm my email/ }))
}

async function typeCode() {
  await screen.findByTestId('join-outcomes')
  await userEvent.click(await screen.findByLabelText('Digit 1'))
  await userEvent.paste('481205')
  await userEvent.click(screen.getByRole('button', { name: 'Confirm' }))
}

describe('P01 → P02b: the join after the code carries what the player typed (#1382)', () => {
  it('sends the name, callsign and team in the join call after the code', async () => {
    const joins: unknown[] = []
    vi.spyOn(globalThis, 'fetch').mockImplementation(routes(joins))

    await fillAndContinue('Foxtrot Rangers')
    // Positive control: the first call had the details, so the form itself is not the drop point.
    await waitFor(() => { expect(joins).toHaveLength(1) })
    expect(joins[0]).toEqual({ name: 'Wolf Foxtrot', callsign: 'WFOX', team: 'Foxtrot Rangers' })

    await typeCode()
    await waitFor(() => { expect(joins).toHaveLength(2) })
    expect(joins[1]).toEqual({ name: 'Wolf Foxtrot', callsign: 'WFOX', team: 'Foxtrot Rangers' })
    expect(await screen.findByRole('heading', { name: 'Email confirmed' })).toBeInTheDocument()
  })

  it('uses the details once: they leave the tab after the join', async () => {
    const joins: unknown[] = []
    vi.spyOn(globalThis, 'fetch').mockImplementation(routes(joins))
    await fillAndContinue('')
    await typeCode()
    await waitFor(() => { expect(joins).toHaveLength(2) })
    expect(joins[1]).toEqual({ name: 'Wolf Foxtrot', callsign: 'WFOX', team: '' })
    expect(Object.keys(sessionStorage).filter((k) => k.startsWith('blufor.join.'))).toEqual([])
  })
})
