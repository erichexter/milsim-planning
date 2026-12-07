import type { MyJoinState } from '../lib/api'

/** P03, P03b and P04: the five answers to "where do I stand with this side?". */
export function JoinStates({ state, invitedBy }: { state: MyJoinState; invitedBy: string | null }) {
  const side = state.shortName ?? state.sideName
  const leader = invitedBy ?? 'a leader'

  if (state.status === 'OnTheSide') return <Joined state={state} side={side} leader={leader} />
  if (state.status === 'Waitlisted') return <Waitlisted state={state} side={side} />
  if (state.status === 'Offered') return <Offered state={state} side={side} />
  if (state.status === 'WaitingForApproval') return <Waiting leader={leader} />
  if (!state.linkIsOpen) return <Closed state={state} side={side} leader={leader} />
  if (state.sideIsFull) return <Full state={state} side={side} leader={leader} />
  return null
}

function Card({ tone, children, testId }: {
  tone: 'ok' | 'warn' | 'neutral'
  children: React.ReactNode
  testId: string
}) {
  const edge = tone === 'ok' ? 'border-l-ok' : tone === 'warn' ? 'border-l-warn' : 'border-l-line'
  return (
    <section className={`rounded-lg border border-line border-l-4 ${edge} bg-raised p-4`} data-testid={testId}>
      {children}
    </section>
  )
}

/** P04. */
function Joined({ state, side, leader }: { state: MyJoinState; side: string; leader: string }) {
  return (
    <Card tone="ok" testId="state-joined">
      <h2 className="text-lg font-semibold text-fg">You joined {side}</h2>
      <p className="mt-1 text-sm text-muted">
        {[state.callsign, state.sideName, state.eventName].filter(Boolean).join(' · ')}
      </p>

      <h3 className="mt-4 text-sm font-semibold text-fg">What happens next</h3>
      <ul className="mt-2 flex flex-col gap-3 text-sm">
        <li>
          <span className="font-medium text-fg">Before {side}'s link closes</span>
          <span className="block text-muted">You get a squad and an email.</span>
        </li>
        <li>
          <span className="font-medium text-fg">Any time</span>
          <span className="block text-muted">Read {side}'s briefing and map.</span>
        </li>
        <li>
          <span className="font-medium text-fg">When {leader} sends {side}</span>
          {/* THE ONE THING THEY CANNOT DO YET, said as a future and not as a broken link. A
              player who taps through to Tracking before the send sees an empty app and thinks
              the join failed. */}
          <span className="block text-muted">
            {state.sentToTracking
              ? `${side} is open in BLUFOR Tracking now.`
              : `${side} opens in BLUFOR Tracking; we email you.`}
          </span>
        </li>
      </ul>
    </Card>
  )
}

/** P03b, waiting in the queue. */
function Waitlisted({ state, side }: { state: MyJoinState; side: string }) {
  return (
    <Card tone="warn" testId="state-waitlisted">
      <h2 className="text-lg font-semibold text-fg">You are on {side}'s waitlist</h2>
      {state.waitlistPosition !== null && (
        <p className="mt-1 text-sm text-fg" data-testid="waitlist-position">
          You are number {state.waitlistPosition} in the queue.
        </p>
      )}
      <p className="mt-2 text-sm text-muted">
        We email you if a place opens. Longest wait goes first, so your number only goes down.
      </p>
      <p className="mt-2 text-sm text-muted">Your event ticket is not affected.</p>
    </Card>
  )
}

/** P03b, a place is being held. */
function Offered({ state, side }: { state: MyJoinState; side: string }) {
  const until = state.offerExpiresAt ? new Date(state.offerExpiresAt) : null
  const ok = until && !Number.isNaN(until.getTime())
  return (
    <Card tone="ok" testId="state-offered">
      <h2 className="text-lg font-semibold text-fg">A place on {side} is held for you</h2>
      {/* THE DEADLINE IS THE WHOLE MESSAGE. An offer with no visible expiry is one somebody
          finds out about after it has gone. */}
      <p className="mt-1 text-sm text-fg">
        {ok
          ? `Take it before ${until.toLocaleString('en-US', { weekday: 'long', hour: 'numeric', minute: '2-digit' })}.`
          : 'Take it soon: the offer expires.'}
      </p>
      <p className="mt-2 text-sm text-muted">
        If you do not, the place goes to the next person on the waitlist.
      </p>
    </Card>
  )
}

/** P03, waiting for a leader. */
function Waiting({ leader }: { leader: string }) {
  return (
    <Card tone="warn" testId="state-waiting">
      <h2 className="text-lg font-semibold text-fg">Waiting for approval</h2>
      <p className="mt-1 text-sm text-muted">
        You joined by link and are not on {leader}'s list. You see nothing of the plan until a
        leader approves; we email you.
      </p>
    </Card>
  )
}

/** P03, the link is shut. */
function Closed({ state, side, leader }: { state: MyJoinState; side: string; leader: string }) {
  const on = state.linkClosedAt ? new Date(state.linkClosedAt) : null
  const when = on && !Number.isNaN(on.getTime())
    ? on.toLocaleDateString('en-US', { month: 'short', day: 'numeric' })
    : null
  return (
    <Card tone="neutral" testId="state-closed">
      <h2 className="text-lg font-semibold text-fg">
        {side}'s link {when ? `closed on ${when}` : 'is closed'}
      </h2>
      {/* A DEAD END NEEDS A NEXT STEP. "Closed" on its own leaves somebody who wants to play
          with nothing to do, and they will not guess that asking still works. */}
      <p className="mt-1 text-sm text-muted">
        Ask {leader} in {side}'s Facebook group or group text for a late place.
      </p>
    </Card>
  )
}

/** P03, every place taken. */
function Full({ state, side, leader }: { state: MyJoinState; side: string; leader: string }) {
  return (
    <Card tone="ok" testId="state-full">
      <h2 className="text-lg font-semibold text-fg">{side} is full</h2>
      <p className="mt-1 text-sm text-muted">
        {leader} capped {side} and all the places are taken.
        {state.waitlistWhenFull && ` Join ${side}'s waitlist and we email you if a place opens.`}
      </p>
      {/* SAID ON EVERY SCREEN THAT LOOKS LIKE A REFUSAL. Somebody who has paid for a ticket
          and then reads "full" needs to know the two are not connected. */}
      <p className="mt-3 text-sm text-muted">Your event ticket is not affected.</p>
    </Card>
  )
}
