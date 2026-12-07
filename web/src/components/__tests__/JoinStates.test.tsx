import { describe, expect, it } from 'vitest'
import { render, screen } from '@testing-library/react'
import { JoinStates } from '@/components/JoinStates'
import type { MyJoinState } from '@/lib/api'

const BASE: MyJoinState = {
  planId: 'p1',
  sideName: 'Task Force Raven',
  shortName: 'Raven',
  eventName: 'OP: KESTREL RIDGE',
  status: 'none',
  linkIsOpen: true,
  linkClosedAt: null,
  sideIsFull: false,
  waitlistWhenFull: true,
  waitlistPosition: null,
  offerExpiresAt: null,
  callsign: null,
  sentToTracking: false,
}

const show = (over: Partial<MyJoinState>) =>
  render(<JoinStates state={{ ...BASE, ...over }} invitedBy="BARON" />)

describe('Join states P03, P03b, P04 (#1006)', () => {
  it('shows nothing when the link is open and there is room', () => {
    /* The control for every card below. Without it, "always show the full card" passes most
     * of these and a player who can simply join is told the side is full. */
    const { container } = show({})
    expect(container).toBeEmptyDOMElement()
  })

  it('says a full side is full, and that the ticket is separate', () => {
    /* Somebody who has paid for a ticket and then reads "full" needs to know the two are not
     * connected. */
    show({ sideIsFull: true })
    expect(screen.getByTestId('state-full')).toHaveTextContent('Raven is full')
    expect(screen.getByText(/ticket is not affected/)).toBeInTheDocument()
  })

  it('gives a closed link a next step instead of a dead end', () => {
    /* "Closed" on its own leaves somebody who wants to play with nothing to do, and they will
     * not guess that asking still works. */
    show({ linkIsOpen: false, linkClosedAt: '2099-12-10T23:59:00Z' })
    const card = screen.getByTestId('state-closed')
    expect(card).toHaveTextContent('closed on Dec 10')
    expect(card).toHaveTextContent('Ask BARON')
  })

  it('tells a waitlisted player their own number and which way it moves', () => {
    show({ status: 'Waitlisted', waitlistPosition: 3 })
    expect(screen.getByTestId('waitlist-position')).toHaveTextContent('number 3')
    expect(screen.getByText(/your number only goes down/)).toBeInTheDocument()
  })

  it('puts the deadline on an offer, because that is the whole message', () => {
    /* An offer with no visible expiry is one somebody finds out about after it has gone. */
    show({ status: 'Offered', offerExpiresAt: '2099-04-18T17:00:00Z' })
    expect(screen.getByTestId('state-offered')).toHaveTextContent(/Take it before/)
  })

  it('still reads sensibly when the offer has no usable date', () => {
    // The control: a bad date must not print "Invalid Date" at somebody.
    show({ status: 'Offered', offerExpiresAt: 'not-a-date' })
    const card = screen.getByTestId('state-offered')
    expect(card).toHaveTextContent('the offer expires')
    expect(card).not.toHaveTextContent('Invalid')
  })

  it('says why a waiting player sees nothing', () => {
    show({ status: 'WaitingForApproval' })
    expect(screen.getByTestId('state-waiting'))
      .toHaveTextContent('You see nothing of the plan until a leader approves')
  })

  it('P04 does not promise Tracking before the side is sent', () => {
    /* A player who taps through to Tracking before the send sees an empty app and thinks the
     * join failed. */
    show({ status: 'OnTheSide', callsign: 'VIPER' })
    const card = screen.getByTestId('state-joined')
    expect(card).toHaveTextContent('You joined Raven')
    expect(card).toHaveTextContent('VIPER')
    expect(card).toHaveTextContent('opens in BLUFOR Tracking; we email you')
  })

  it('P04 says Tracking is open once the side has been sent', () => {
    show({ status: 'OnTheSide', sentToTracking: true })
    expect(screen.getByTestId('state-joined')).toHaveTextContent('open in BLUFOR Tracking now')
  })
})
