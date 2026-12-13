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

const show = (over: Partial<MyJoinState>, onAction?: (w: 'accept' | 'leave') => void) =>
  render(<JoinStates state={{ ...BASE, ...over }} invitedBy="BARON" onAction={onAction} />)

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

  it('sends a full side to the join form for the waitlist, with no bare join button (#1401)', () => {
    /* A bare button joined with `{}`: no name, no callsign. The waitlist now goes through the join form,
     * which the join page shows under this card. */
    show({ sideIsFull: true })
    expect(screen.getByTestId('state-full')).toHaveTextContent("Join Raven's waitlist with the form below")
    expect(screen.queryByTestId('join-waitlist')).not.toBeInTheDocument()
  })

  it('offers no waitlist button when the side keeps no waitlist', () => {
    // The control. A button that promises a waitlist that does not exist is a lie with a tap target.
    show({ sideIsFull: true, waitlistWhenFull: false })
    expect(screen.getByTestId('state-full')).toBeInTheDocument()
    expect(screen.queryByTestId('join-waitlist')).not.toBeInTheDocument()
  })

  it('starts the sentence with a capital when the leader is not named', () => {
    // "a leader capped Raven..." is what the first real screenshot of a full side said.
    render(<JoinStates state={{ ...BASE, sideIsFull: true }} invitedBy={null} />)
    expect(screen.getByTestId('state-full')).toHaveTextContent('A leader capped Raven')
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
    expect(screen.getByTestId('waitlist-position')).toHaveTextContent('#3')
    expect(screen.getByText(/your number only goes down/)).toBeInTheDocument()
  })

  it('lets a waitlisted player leave, with a real button', () => {
    /* A styled link cannot be reached by a keyboard or a screen reader, and leaving a queue is
     * an action. The issue asks for this by name. */
    const acted: string[] = []
    show({ status: 'Waitlisted', waitlistPosition: 3 }, (w) => acted.push(w))
    const leave = screen.getByTestId('leave-waitlist')
    expect(leave.tagName).toBe('BUTTON')
    leave.click()
    expect(acted).toEqual(['leave'])
  })

  it('offers "No thanks" as a real button, not styled text', () => {
    /* THE ISSUE'S OWN CRITERION. Saying no frees the place for the next person at once, so
     * somebody who cannot reach the control holds up a queue. */
    const acted: string[] = []
    show({ status: 'Offered', offerExpiresAt: '2099-04-18T17:00:00Z' }, (w) => acted.push(w))
    const no = screen.getByTestId('no-thanks')
    expect(no.tagName).toBe('BUTTON')
    no.click()
    expect(acted).toEqual(['leave'])
  })

  it('confirms a place through the same control set', () => {
    const acted: string[] = []
    show({ status: 'Offered', offerExpiresAt: '2099-04-18T17:00:00Z' }, (w) => acted.push(w))
    screen.getByTestId('confirm-place').click()
    expect(acted).toEqual(['accept'])
  })

  it('says an expired offer expired, and where they are now', () => {
    /* Falling through to the waitlist card would leave somebody wondering what happened to the
     * place they were offered. */
    show({ status: 'Lapsed', waitlistPosition: 9 })
    const card = screen.getByTestId('state-lapsed')
    expect(card).toHaveTextContent('Offer expired')
    expect(card).toHaveTextContent('#9')
  })

  it('tells a declined person they were not accepted, with no way back in (#1224)', () => {
    show({ status: 'Declined' })
    expect(screen.getByTestId('state-declined')).toHaveTextContent('Not accepted')
    expect(screen.queryByTestId('state-lapsed')).toBeNull()
    expect(screen.queryByRole('button')).toBeNull()
  })

  it('puts the deadline and the time left on an offer', () => {
    /* An offer with no visible expiry is one somebody finds out about after it has gone, and a
     * date alone needs arithmetic from somebody reading a phone. */
    show({ status: 'Offered', offerExpiresAt: '2099-04-18T17:00:00Z' })
    const card = screen.getByTestId('state-offered')
    expect(card).toHaveTextContent(/Confirm by/)
    expect(card).toHaveTextContent(/time left: \d+ h/)
  })

  it('still reads sensibly when the offer has no usable date', () => {
    // The control: a bad date must not print "Invalid Date" at somebody.
    show({ status: 'Offered', offerExpiresAt: 'not-a-date' })
    const card = screen.getByTestId('state-offered')
    expect(card).toHaveTextContent('Confirm soon')
    expect(card).not.toHaveTextContent('Invalid')
    expect(card).not.toHaveTextContent('NaN')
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
    expect(card).toHaveTextContent('opens in BLUFOR Tracking when it is sent')
  })

  it('P04 says Tracking is open once the side has been sent', () => {
    show({ status: 'OnTheSide', sentToTracking: true })
    expect(screen.getByTestId('state-joined')).toHaveTextContent('open in BLUFOR Tracking now')
  })
})
