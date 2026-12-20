import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ACCOUNT, json, renderAt, routeFetch } from '@/test/render'
import { clearSession, saveTokens } from '@/lib/session'

/*
 * #1401: the waitlist of a full side goes through the SAME join form as a place (name, callsign, team), and the
 * page says WAITLIST, never "you joined". Before, a bare "Join the waitlist" button posted `{}` and the roster
 * row got the email as the name and no callsign.
 */
const SLUG = 'raven-kestrel-ridge'
const DETAILS = { name: 'Wolf Foxtrot', callsign: 'WFOX', team: 'Foxtrot Rangers' }
const VIEW = {
  sideName: 'Task Force Raven', eventName: 'OP: KESTREL RIDGE', startsOn: '2099-04-18', endsOn: '2099-04-19',
  isOpen: true, placesLeft: 0, waitlistWhenFull: true, shortName: 'Raven', invitedBy: 'BARON', about: null,
  fieldName: null, ticketUrl: null, cap: 2, taken: 2, closesAt: null, approveOffListJoins: false,
}
const NONE = {
  planId: null, sideName: 'Task Force Raven', shortName: 'Raven', eventName: 'OP: KESTREL RIDGE',
  status: 'none', linkIsOpen: true, linkClosedAt: null, sideIsFull: true, waitlistWhenFull: true,
  waitlistPosition: null, offerExpiresAt: null, callsign: null, sentToTracking: false,
}
const WAITLISTED = { ...NONE, planId: 'p1', status: 'Waitlisted', waitlistPosition: 1, callsign: 'WFOX' }

beforeEach(() => {
  vi.restoreAllMocks()
  clearSession()
  sessionStorage.clear()
})

async function fill() {
  await userEvent.type(await screen.findByLabelText('Email'), 'wolf.foxtrot@example.com')
  await userEvent.type(screen.getByLabelText('Password'), 'correct horse battery')
  await userEvent.type(screen.getByLabelText(/Name/), DETAILS.name)
  await userEvent.type(screen.getByLabelText(/Callsign/), DETAILS.callsign)
  await userEvent.type(screen.getByLabelText(/Team/), DETAILS.team)
  await userEvent.click(screen.getByRole('button', { name: 'Continue: join the waitlist' }))
}

describe('the waitlist goes through the join form (#1401)', () => {
  it('signed in and confirmed: the form sends the details, and the page then says waitlist #1', async () => {
    saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
    const joins: unknown[] = []
    let joined = false
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({
      'GET /plan/api/account': () => json(ACCOUNT),
      [`GET /plan/api/join/${SLUG}`]: () => json(VIEW),
      [`GET /plan/api/join/${SLUG}/me`]: () => json(joined ? WAITLISTED : NONE),
      'POST /airsoft-api/auth/enter': () => json({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600, created: false }),
      [`POST /plan/api/join/${SLUG}`]: (init) => {
        joins.push(JSON.parse(init?.body as string))
        joined = true
        return json({ planId: 'p1', status: 'Waitlisted', alreadyOnTheList: false })
      },
    }))
    renderAt(`/join/${SLUG}`)

    expect(await screen.findByTestId('state-full')).toBeInTheDocument()
    expect(screen.getByTestId('waitlist-note')).toHaveTextContent("This puts you on Raven's waitlist, not on the side.")
    await fill()

    await waitFor(() => { expect(joins).toHaveLength(1) })
    expect(joins[0]).toEqual(DETAILS)
    expect(await screen.findByTestId('waitlist-position')).toHaveTextContent('#1')
    expect(screen.queryByTestId('state-joined')).not.toBeInTheDocument()
    expect(screen.queryByText(/You joined/)).not.toBeInTheDocument()
    expect(screen.queryByTestId('join-form-fields')).not.toBeInTheDocument()
  })

  it('signed out and new: the details survive the email code, and every page says waitlist', async () => {
    const joins: unknown[] = []
    let signedIn = false
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({
      'GET /plan/api/account': () => (signedIn ? json({ ...ACCOUNT, emailConfirmed: false }) : new Response(null, { status: 401 })),
      [`GET /plan/api/join/${SLUG}`]: () => json(VIEW),
      [`GET /plan/api/join/${SLUG}/me`]: () => (joins.length === 2 ? json(WAITLISTED) : new Response(null, { status: 401 })),
      'POST /airsoft-api/auth/enter': () => {
        signedIn = true
        return json({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600, created: true })
      },
      [`POST /plan/api/join/${SLUG}`]: (init) => {
        joins.push(JSON.parse(init?.body as string))
        return joins.length === 1
          ? json({ error: 'Confirm your email first.', reason: 'emailNotConfirmed' }, 403)
          : json({ planId: 'p1', status: 'Waitlisted', alreadyOnTheList: false })
      },
      'GET /plan/api/account/email-confirmation': () => json({ confirmed: false, email: 'wolf.foxtrot@example.com', confirmedAt: null, codeSentAt: 'x', codeExpiresAt: 'y' }),
      'POST /plan/api/account/email-confirmation/verify': () => json({ confirmed: true, email: 'wolf.foxtrot@example.com', confirmedAt: 'now', codeSentAt: 'x', codeExpiresAt: 'y' }),
      'GET /plan/api/plans': () => json({ lead: [], helpPlan: [], playIn: [] }),
    }))
    renderAt(`/join/${SLUG}`)

    expect(await screen.findByRole('heading', { name: "Join Raven's waitlist" })).toBeInTheDocument()
    await fill()

    // P02b: the waitlist outcome, not "you are in".
    const outcome = await screen.findByTestId('waitlist-outcome')
    expect(outcome).toHaveTextContent('you go on the waitlist')
    expect(screen.queryByText(/you are in/)).not.toBeInTheDocument()

    await userEvent.click(await screen.findByLabelText('Digit 1'))
    await userEvent.paste('481205')
    await userEvent.click(screen.getByRole('button', { name: 'Confirm' }))
    await waitFor(() => { expect(joins).toHaveLength(2) })
    expect(joins[0]).toEqual(DETAILS)
    expect(joins[1]).toEqual(DETAILS)

    await userEvent.click(await screen.findByRole('button', { name: 'Continue' }))
    expect(await screen.findByTestId('waitlist-position')).toHaveTextContent('#1')
    expect(screen.queryByTestId('state-joined')).not.toBeInTheDocument()
  })

  it('a side with room keeps the ordinary wording (control)', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(routeFetch({
      'GET /plan/api/account': () => new Response(null, { status: 401 }),
      [`GET /plan/api/join/${SLUG}`]: () => json({ ...VIEW, placesLeft: 5, taken: 0, cap: 5 }),
      [`GET /plan/api/join/${SLUG}/me`]: () => new Response(null, { status: 401 }),
    }))
    renderAt(`/join/${SLUG}`)
    expect(await screen.findByRole('heading', { name: 'Join Raven' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Continue: confirm my email' })).toBeInTheDocument()
    expect(screen.queryByTestId('waitlist-note')).not.toBeInTheDocument()
  })
})
