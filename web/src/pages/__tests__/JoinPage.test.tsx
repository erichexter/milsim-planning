import { describe, expect, it, vi, beforeEach } from 'vitest'
import { screen } from '@testing-library/react'
import { json, renderAt, routeFetch } from '@/test/render'

const VIEW = {
  sideName: 'Task Force Raven',
  eventName: 'OP: KESTREL RIDGE',
  startsOn: '2099-04-18',
  endsOn: '2099-04-19',
  isOpen: true,
  placesLeft: 36,
  waitlistWhenFull: true,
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

beforeEach(() => { vi.restoreAllMocks() })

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

  it('shows the places left and the cap', async () => {
    mock(VIEW)
    renderAt(ROUTE)
    const places = await screen.findByTestId('places')
    expect(places).toHaveTextContent('36 places left')
    expect(places).toHaveTextContent('164 of 200 taken')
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
