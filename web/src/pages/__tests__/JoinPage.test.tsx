import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { json, renderAt, routeFetch } from '@/test/render'
import { clearSession, saveTokens } from '@/lib/session'

const VIEW = {
  sideName: 'Task Force Raven',
  eventName: 'OP: KESTREL RIDGE',
  startsOn: '2099-04-18',
  endsOn: '2099-04-19',
  isOpen: true,
  placesLeft: 36,
  waitlistWhenFull: true,
  shortName: 'Raven',
  invitedBy: 'BARON',
  about: 'We hold the ridge. 5 platoons, squads of 10.',
  fieldName: 'Kestrel Ranch, Dripping Springs, TX',
  ticketUrl: 'https://kestrelranch.example/tickets',
  cap: 200,
  taken: 164,
  closesAt: null,
  approveOffListJoins: true,
}

const ROUTE = '/join/raven-kestrel-ridge'
const API = 'GET /plan/api/join/raven-kestrel-ridge'

beforeEach(() => {
  vi.restoreAllMocks()
  /* SIGNED OUT BY DEFAULT. That is who opens this page: somebody who tapped a link in a
     Facebook post. A leftover session from another test would hide the common case. */
  clearSession()
})

const MINE = {
  planId: 'p1', sideName: 'Task Force Raven', shortName: 'Raven', eventName: 'OP: KESTREL RIDGE',
  status: 'OnTheSide', linkIsOpen: true, linkClosedAt: null, sideIsFull: false,
  waitlistWhenFull: true, waitlistPosition: null, offerExpiresAt: null, callsign: 'VIPER',
  sentToTracking: false,
}

const mock = (view: unknown, status = 200) => {
  vi.spyOn(globalThis, 'fetch').mockImplementation(
    routeFetch({
      /* The app boots before the route renders, and it asks who is signed in. Nobody is: that
         is the whole point of this page. */
      'GET /plan/api/account': () => new Response(null, { status: 401 }),
      [API]: () => (status === 200 ? json(view) : new Response(null, { status })),
    }),
  )
}

describe('Join states on the page (#1006)', () => {
  it('replaces the form when the person is already on the side', async () => {
    /* Showing somebody who is already on the side a form to join it again is how a person ends
     * up unsure whether their place is real. */
    saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => new Response(null, { status: 401 }),
        [API]: () => json(VIEW),
        'GET /plan/api/join/raven-kestrel-ridge/me': () => json(MINE),
      }),
    )
    renderAt(ROUTE)

    expect(await screen.findByTestId('state-joined')).toBeInTheDocument()
    expect(screen.queryByTestId('join-form-fields')).not.toBeInTheDocument()
  })

  it('does not head a joined player with an invitation to join', async () => {
    /* The screenshot caught this. "Join Raven" and "use the email you signed up with" sat above
     * "You joined Raven", which reads as though the join did not take. */
    saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => new Response(null, { status: 401 }),
        [API]: () => json(VIEW),
        'GET /plan/api/join/raven-kestrel-ridge/me': () => json(MINE),
      }),
    )
    renderAt(ROUTE)

    await screen.findByTestId('state-joined')
    expect(screen.queryByRole('heading', { name: 'Join Raven' })).not.toBeInTheDocument()
    expect(screen.queryByText(/use the email you signed up with/)).not.toBeInTheDocument()
    expect(screen.queryByTestId('who-sees-what')).not.toBeInTheDocument()
  })

  it('actually leaves the waitlist when the button is pressed, and shows where that lands', async () => {
    /* PRESS THE BUTTON ON THE REAL PAGE. The page once mounted these cards with no handler, so
     * every action button rendered and did nothing, and every component test passed because each
     * one supplied its own spy. This goes through the real route and asks the server again. */
    saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
    const left: string[] = []
    let calls = 0
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => new Response(null, { status: 401 }),
        [API]: () => json(VIEW),
        'GET /plan/api/join/raven-kestrel-ridge/me': () => {
          calls += 1
          return json(calls === 1 ? { ...MINE, status: 'Waitlisted', waitlistPosition: 4 } : { ...MINE, status: 'Lapsed', waitlistPosition: null })
        },
        'POST /plan/api/join/offers/p1/leave': () => {
          left.push('leave')
          return new Response(null, { status: 204 })
        },
      }),
    )
    renderAt(ROUTE)

    await userEvent.click(await screen.findByTestId('leave-waitlist'))
    await waitFor(() => { expect(left).toEqual(['leave']) })
    /* AND IT ASKED AGAIN, because only the server knows what comes next. */
    expect(await screen.findByTestId('state-lapsed')).toBeInTheDocument()
  })

  it('joins the waitlist of a full side from the card', async () => {
    saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
    const joined: string[] = []
    let calls = 0
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => new Response(null, { status: 401 }),
        [API]: () => json(VIEW),
        'GET /plan/api/join/raven-kestrel-ridge/me': () => {
          calls += 1
          return json(calls === 1
            ? { ...MINE, planId: null, status: 'none', sideIsFull: true }
            : { ...MINE, status: 'Waitlisted', waitlistPosition: 1 })
        },
        'POST /plan/api/join/raven-kestrel-ridge': () => {
          joined.push('join')
          return json({ planId: 'p1', status: 'Waitlisted', alreadyOnTheList: false })
        },
      }),
    )
    renderAt(ROUTE)

    await userEvent.click(await screen.findByTestId('join-waitlist'))
    await waitFor(() => { expect(joined).toEqual(['join']) })
    expect(await screen.findByTestId('waitlist-position')).toHaveTextContent('#1')
  })

  it('shows the form when nobody is signed in', async () => {
    /* The control, and the common case: most people arriving from a Facebook post have no
     * account, so that call fails and must change nothing. */
    vi.spyOn(globalThis, 'fetch').mockImplementation(
      routeFetch({
        'GET /plan/api/account': () => new Response(null, { status: 401 }),
        [API]: () => json(VIEW),
        'GET /plan/api/join/raven-kestrel-ridge/me': () => new Response(null, { status: 401 }),
      }),
    )
    renderAt(ROUTE)

    expect(await screen.findByTestId('join-form-fields')).toBeInTheDocument()
    expect(screen.queryByTestId('state-joined')).not.toBeInTheDocument()
  })
})

describe('Join page P01 (#1005)', () => {
  it('works with no account and no token', async () => {
    /* The person arriving tapped a link in a Facebook post. They are signed in to nothing. */
    mock(VIEW)
    renderAt(ROUTE)
    expect(await screen.findByTestId('join-page')).toBeInTheDocument()
  })

  it('names who is inviting, by callsign', async () => {
    mock(VIEW)
    renderAt(ROUTE)
    expect(await screen.findByTestId('invited-by')).toHaveTextContent('BARON invites you to join BLUFOR')
  })

  it('carries the brand, because a stranger has never seen this product', async () => {
    /* An unbranded page asking for an email and a password is the shape of a phishing page,
     * and somebody arriving from a Facebook post has no other way to tell. */
    mock(VIEW)
    renderAt(ROUTE)
    await screen.findByTestId('join-page')
    expect(screen.getAllByText('BLUFOR').length).toBeGreaterThan(0)
  })

  it('says who sees what before anybody types anything', async () => {
    /* A player hands over a name, a callsign and an emergency contact. They deserve to know
     * where each one goes, before they type it and not after. */
    mock(VIEW)
    renderAt(ROUTE)
    const note = await screen.findByTestId('who-sees-what')
    expect(note).toHaveTextContent('OPFOR sees nothing')
    expect(note).toHaveTextContent("co-leaders and your unit leaders see your email")
  })

  it('says a ticket is not included', async () => {
    /* Somebody who joins a side and assumes they have a ticket arrives at a gate without one. */
    mock(VIEW)
    renderAt(ROUTE)
    expect(await screen.findByText(/does not sell or hold a ticket/)).toBeInTheDocument()
  })

  it('uses the long name once and the short one below it', async () => {
    /* P01's hero says "Task Force Raven" and then every line under it says "Raven". A player
     * reads the long form once and the short one six times. */
    mock(VIEW)
    renderAt(ROUTE)
    expect(await screen.findByRole('heading', { name: 'Task Force Raven' })).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Raven places' })).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Join Raven' })).toBeInTheDocument()
  })

  it('falls back to the full name when there is no short one', async () => {
    // The control. Without it, "always print Raven" passes the test above.
    mock({ ...VIEW, shortName: null })
    renderAt(ROUTE)
    expect(await screen.findByRole('heading', { name: 'Join Task Force Raven' })).toBeInTheDocument()
  })

  it('shows the places left and the cap', async () => {
    mock(VIEW)
    renderAt(ROUTE)
    const places = await screen.findByTestId('places')
    expect(places).toHaveTextContent('36 places left')
    expect(places).toHaveTextContent('164 of 200 taken')
  })

  it('asks for one password of ten characters or more', async () => {
    /* P01 says "10 characters or more" in the field itself. A player who finds that out only
     * after their password is refused, on a phone, in a Facebook browser, gives up. */
    mock(VIEW)
    renderAt(ROUTE)
    const pw = await screen.findByLabelText(/Password/)
    expect(pw).toHaveAttribute('minLength', '10')
    expect(pw).toHaveAttribute('placeholder', '10 characters or more')
  })

  it('is one form for a new player and a returning one', async () => {
    /* The board: "Have an account? Same form, we sign you in." A player on a phone must not
     * have to work out which of two buttons they are. */
    mock(VIEW)
    renderAt(ROUTE)
    expect(await screen.findByText(/Same form, we sign you in/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /Continue: confirm my email/ })).toBeInTheDocument()
  })

  it('asks for a name and a callsign, and makes the team optional', async () => {
    mock(VIEW)
    renderAt(ROUTE)
    expect(await screen.findByLabelText(/Name \*/)).toBeRequired()
    expect(screen.getByLabelText(/Callsign \*/)).toBeRequired()
    expect(screen.getByLabelText(/^Team/)).not.toBeRequired()
  })

  it('does not ask for an emergency contact yet', async () => {
    /* The board draws one. It is split to #1156, because it is a third party's phone number
     * and nobody has approved the rules for keeping it. This test fails the day somebody adds
     * the field without those rules. */
    mock(VIEW)
    renderAt(ROUTE)
    await screen.findByTestId('join-form-fields')
    expect(screen.queryByLabelText(/Emergency/i)).not.toBeInTheDocument()
  })

  it('offers no form at all when the link is closed', async () => {
    mock({ ...VIEW, isOpen: false })
    renderAt(ROUTE)
    expect(await screen.findByTestId('join-closed')).toBeInTheDocument()
    expect(screen.queryByTestId('join-form-fields')).not.toBeInTheDocument()
  })

  it('says "1 place left", not "1 places left"', async () => {
    /* The screenshot of a real side with a cap of one read "1 places left". It is the number a
     * player decides on, so it is the one that must read as a person wrote it. */
    mock({ ...VIEW, cap: 1, taken: 0, placesLeft: 1 })
    renderAt(ROUTE)
    const places = await screen.findByTestId('places')
    expect(places).toHaveTextContent('1 place left on Raven')
    expect(places).not.toHaveTextContent('1 places')
  })

  it('still says "places" for every other count', async () => {
    // The control: "always print place" would pass the test above.
    mock({ ...VIEW, placesLeft: 36 })
    renderAt(ROUTE)
    expect(await screen.findByTestId('places')).toHaveTextContent('36 places left')
  })

  it('says plainly when the link is closed', async () => {
    mock({ ...VIEW, isOpen: false })
    renderAt(ROUTE)
    expect(await screen.findByTestId('link-closed')).toBeInTheDocument()
  })

  it('tells a person a dead link is dead, not an error', async () => {
    /* People paste old links into Facebook groups months later. This is a normal thing to see,
     * not a crash, and it must not show a stack or a blank page. */
    mock(null, 404)
    renderAt(ROUTE)
    expect(await screen.findByText('That link does not work')).toBeInTheDocument()
  })

  it('still renders when the side filled almost nothing in', async () => {
    // A leader can share the link before they have written the description or set a cap.
    mock({
      ...VIEW, about: null, fieldName: null, ticketUrl: null, cap: null,
      placesLeft: null, invitedBy: null, startsOn: null, endsOn: null,
    })
    renderAt(ROUTE)
    expect(await screen.findByTestId('join-page')).toBeInTheDocument()
    expect(screen.queryByText(/null/)).not.toBeInTheDocument()
    expect(screen.queryByText(/undefined/)).not.toBeInTheDocument()
  })
})
