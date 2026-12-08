import { useState } from 'react'
import type { MyJoinState } from '../lib/api'

/** P03, P03b and P04: the answers to "where do I stand with this side?". */
export function JoinStates({ state, invitedBy, onAction }: {
  state: MyJoinState
  invitedBy: string | null
  onAction?: (what: 'accept' | 'leave' | 'join') => Promise<void> | void
}) {
  const side = state.shortName ?? state.sideName
  const leader = invitedBy ?? 'a leader'
  const [busy, setBusy] = useState(false)

  async function act(what: 'accept' | 'leave' | 'join') {
    if (!onAction) return
    setBusy(true)
    try { await onAction(what) } finally { setBusy(false) }
  }

  if (state.status === 'OnTheSide') return <Joined state={state} side={side} leader={leader} />
  if (state.status === 'Offered') {
    return (
      <Offered
        state={state}
        busy={busy}
        onAccept={() => void act('accept')}
        onDecline={() => void act('leave')}
      />
    )
  }
  if (state.status === 'Waitlisted') {
    return <Waitlisted state={state} side={side} busy={busy} onLeave={() => void act('leave')} />
  }
  /* LAPSED IS ITS OWN SCREEN, not a silent fall-through to the waitlist card. Somebody whose
     offer ran out needs to know that is what happened, and where they are now. */
  if (state.status === 'Lapsed') return <Lapsed state={state} side={side} />
  /* DECLINED IS NOT LAPSED (#1224). A leader said no, so the page offers no way back in. */
  if (state.status === 'Declined') {
    return (
      <Card tone="neutral" testId="state-declined">
        <h2 className="text-lg font-semibold text-fg">Not accepted</h2>
        <p className="mt-1 text-sm text-muted">{`A leader of ${side} did not accept your join. Ask ${leader} if you think this is a mistake.`}</p>
      </Card>
    )
  }
  if (state.status === 'WaitingForApproval') return <Waiting leader={leader} />
  if (!state.linkIsOpen) return <Closed state={state} side={side} leader={leader} />
  if (state.sideIsFull) {
    return <Full state={state} side={side} leader={leader} busy={busy} onJoin={() => void act('join')} />
  }
  return null
}

function Card({ tone, children, testId }: {
  tone: 'ok' | 'warn' | 'neutral'
  children: React.ReactNode
  testId: string
}) {
  const edge = tone === 'ok' ? 'border-l-ok' : tone === 'warn' ? 'border-l-warn' : 'border-l-line'
  return (
    <section className={`rounded-control border border-line border-l-4 ${edge} bg-raised p-4`} data-testid={testId}>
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
              : `${side} opens in BLUFOR Tracking when it is sent.`}
          </span>
        </li>
      </ul>
    </Card>
  )
}

/** P03b, waiting in the queue. */
function Waitlisted({ state, side, onLeave, busy }: {
  state: MyJoinState; side: string; onLeave: () => void; busy: boolean
}) {
  return (
    <Card tone="warn" testId="state-waitlisted">
      <h2 className="text-lg font-semibold text-fg">On the waitlist</h2>
      <p className="mt-1 text-sm text-muted" data-testid="waitlist-position">
        {state.waitlistPosition !== null
          ? `You are #${state.waitlistPosition} on ${side}'s waitlist. We email you if a place opens.`
          : `You are on ${side}'s waitlist. We email you if a place opens.`}
      </p>
      <p className="mt-2 text-sm text-muted">
        Longest wait goes first, so your number only goes down.
      </p>
      <p className="mt-2 text-sm text-muted">Your event ticket is not affected.</p>
      {/* A REAL BUTTON, not a styled link. Somebody using a keyboard or a screen reader has to
          be able to reach it, and leaving a queue is an action. */}
      <button
        type="button"
        onClick={onLeave}
        disabled={busy}
        data-testid="leave-waitlist"
        className="mt-3 text-sm font-medium text-err underline disabled:opacity-50"
      >
        Leave the waitlist
      </button>
    </Card>
  )
}

/** P03b, the offer ran out. */
function Lapsed({ state, side }: { state: MyJoinState; side: string }) {
  return (
    <Card tone="neutral" testId="state-lapsed">
      <h2 className="text-lg font-semibold text-fg">Offer expired</h2>
      <p className="mt-1 text-sm text-muted">
        {state.waitlistPosition !== null
          ? `You did not confirm in time. You are back at #${state.waitlistPosition} on ${side}'s waitlist.`
          : `You did not confirm in time, so the place went to the next person on ${side}'s waitlist.`}
      </p>
    </Card>
  )
}

/** P03b, a place is being held. */
function Offered({ state, onAccept, onDecline, busy }: {
  state: MyJoinState; onAccept: () => void; onDecline: () => void; busy: boolean
}) {
  const until = state.offerExpiresAt ? new Date(state.offerExpiresAt) : null
  const ok = until !== null && !Number.isNaN(until.getTime())
  /* "TIME LEFT" IS WHY THE DEADLINE MEANS ANYTHING. A date on its own needs arithmetic from
     somebody reading a phone in a Facebook browser; hours left does not.
     
     The clock is read ONCE, when the card mounts. Reading it during every render makes the
     component impure, and the number would drift while the page sat open without the text ever
     being wrong enough to notice. */
  const [now] = useState(() => Date.now())
  const hoursLeft = ok ? Math.max(0, Math.round((until.getTime() - now) / 3600000)) : null

  return (
    <Card tone="ok" testId="state-offered">
      <h2 className="text-lg font-semibold text-fg">A place opened for you</h2>
      <p className="mt-1 text-sm text-muted">
        {ok
          ? `Confirm by ${until.toLocaleString('en-US', {
              weekday: 'short', month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit',
            })}${hoursLeft !== null ? ` (time left: ${hoursLeft} h)` : ''} or it goes to the next person.`
          : 'Confirm soon, or the place goes to the next person.'}
      </p>
      <div className="mt-3 flex items-center gap-4">
        <button
          type="button"
          onClick={onAccept}
          disabled={busy}
          data-testid="confirm-place"
          className="rounded-chip bg-button px-4 py-2 text-sm font-medium text-ink disabled:opacity-50"
        >
          Confirm my place
        </button>
        {/* A REAL BUTTON. The board draws "No thanks" as quiet text, and the issue asks for it
            to be reachable: somebody on a keyboard or a screen reader must be able to say no. */}
        <button
          type="button"
          onClick={onDecline}
          disabled={busy}
          data-testid="no-thanks"
          className="text-sm text-muted underline disabled:opacity-50"
        >
          No thanks
        </button>
      </div>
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
function Full({ state, side, leader, busy, onJoin }: {
  state: MyJoinState; side: string; leader: string; busy: boolean; onJoin: () => void
}) {
  /* "A leader" is the fallback when the side has no named owner, and it starts a sentence. */
  const who = leader.charAt(0).toUpperCase() + leader.slice(1)
  return (
    <Card tone="ok" testId="state-full">
      <h2 className="text-lg font-semibold text-fg">{side} is full</h2>
      <p className="mt-1 text-sm text-muted">
        {who} capped {side} and all the places are taken.
        {state.waitlistWhenFull && ` Join ${side}'s waitlist and we email you if a place opens.`}
      </p>
      {/* THE CARD OFFERS THE WAITLIST, SO IT HAS TO HAVE A BUTTON. A state replaces the sign-up
          form, so on a full side there was nothing to press: the card said "join the waitlist"
          and gave a person no way to do it. Only shown when the side keeps a waitlist. */}
      {state.waitlistWhenFull && (
        <button
          type="button"
          onClick={onJoin}
          disabled={busy}
          data-testid="join-waitlist"
          className="mt-3 w-full rounded-chip bg-button px-4 py-2.5 text-sm font-medium text-ink disabled:opacity-50"
        >
          Join {side}'s waitlist
        </button>
      )}
      {/* SAID ON EVERY SCREEN THAT LOOKS LIKE A REFUSAL. Somebody who has paid for a ticket
          and then reads "full" needs to know the two are not connected. */}
      <p className="mt-3 text-sm text-muted">Your event ticket is not affected.</p>
    </Card>
  )
}
