import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router'
import { get, post, publicGet, type JoinPageView, type MyJoinState } from '../lib/api'
import { JoinForm } from '../components/JoinForm'
import { GetTrackingCard } from '../components/GetTrackingCard'
import { JoinStates } from '../components/JoinStates'
import { BluforMark } from '../components/ui'

function dates(view: JoinPageView): string | null {
  const fmt = (iso: string) => {
    const d = new Date(`${iso}T00:00:00`)
    return Number.isNaN(d.getTime())
      ? null
      : d.toLocaleDateString('en-US', { weekday: 'short', month: 'short', day: 'numeric' })
  }
  const a = view.startsOn ? fmt(view.startsOn) : null
  const b = view.endsOn ? fmt(view.endsOn) : null
  if (a && b && a !== b) return `${a} – ${b}`
  return a ?? b
}

export function JoinPage() {
  const { slug = '' } = useParams()
  const [view, setView] = useState<JoinPageView | null>(null)
  const [mine, setMine] = useState<MyJoinState | null>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    publicGet<JoinPageView>(`/join/${slug}`)
      .then(setView)
      .catch(() => { setError('That link does not work.') })

    /* ONLY FOR SOMEBODY SIGNED IN. The page works without this and most people arriving from a
       Facebook post have no account at all, so a failure here is the normal case and must not
       touch what they see. */
    get<MyJoinState>(`/join/${slug}/me`).then(setMine).catch(() => { setMine(null) })
  }, [slug])

  if (error) {
    /* A LINK THAT DOES NOT WORK IS A NORMAL THING TO SEE HERE. People paste old links into
       Facebook groups months later. It says so plainly rather than showing an error page. */
    return (
      <main className="mx-auto max-w-xl px-4 py-16 text-center">
        <h1 className="text-xl font-semibold text-fg">That link does not work</h1>
        <p className="mt-2 text-sm text-muted">
          Ask whoever shared it for a new one. The side may have closed its link.
        </p>
      </main>
    )
  }

  if (!view) return <main className="px-4 py-16 text-center text-sm text-muted">Loading…</main>

  const when = dates(view)
  /* The board uses the long name once, in the hero, and the short one everywhere below it.
     A player reads "Task Force Raven" at the top and "Raven" six times after that. */
  const short = view.shortName ?? view.sideName
  /* THE ACTION BUTTONS DO REAL THINGS. For a while this mounted JoinStates with no handler, so
     "Confirm my place", "No thanks", "Leave the waitlist" and "Join the waitlist" all rendered
     and did nothing. Every component test passed because each supplied its own spy; only
     pressing the button on the real page shows it. */
  async function act(what: 'accept' | 'leave' | 'join') {
    if (!mine) return
    const path =
      what === 'join' ? `/join/${slug}`
      : what === 'accept' ? `/join/offers/${mine.planId}/accept`
      : `/join/offers/${mine.planId}/leave`
    if (what !== 'join' && !mine.planId) return
    await post(path, what === 'join' ? {} : undefined)
    /* ASK AGAIN rather than guess the next state. Declining an offer hands the place to the
       next person and puts this one back at a number; only the server knows which. */
    setMine(await get<MyJoinState>(`/join/${slug}/me`))
  }

  const states = mine
    ? <JoinStates state={mine} invitedBy={view.invitedBy} onAction={act} />
    : null

  return (
    <main data-testid="join-page">
      {/* A PUBLIC PAGE NEEDS THE MARK ON IT. Somebody arriving from a Facebook post has never
          seen this product. An unbranded page asking for an email and a password is the shape of
          a phishing page, and a careful person closes it. */}
      <div className="flex items-center gap-2.5 border-b border-line px-4 py-3 sm:px-8">
        <BluforMark size={24} />
        <span className="text-[17px] font-bold tracking-tight text-fg">BLUFOR</span>
      </div>

      {/* P01's hero. The side name is the biggest thing on the page: somebody arriving from a
          Facebook post needs to know which side this is before anything else. */}
      <header className="border-b border-line bg-raised px-4 py-10 sm:px-8 sm:py-14">
        <div className="mx-auto max-w-5xl">
          {view.invitedBy && (
            <p className="text-sm font-medium text-ok" data-testid="invited-by">
              {view.invitedBy} invites you to join BLUFOR
            </p>
          )}
          <h1 className="mt-2 border-l-4 border-ok pl-4 text-3xl font-bold break-words text-fg sm:text-4xl">
            {view.sideName}
          </h1>
          <p className="mt-3 pl-4 text-sm text-muted sm:text-base">
            for {view.eventName}
            {when && ` · ${when}`}
            {view.fieldName && ` · ${view.fieldName}`}
          </p>
          {!view.isOpen && (
            <p className="mt-4 inline-block rounded-full bg-warn-bg px-3 py-1 text-xs font-medium uppercase text-warn"
               data-testid="link-closed">
              This link is closed
            </p>
          )}
        </div>
      </header>

      <div className="mx-auto grid max-w-5xl grid-cols-1 gap-8 px-4 py-8 sm:px-8 lg:grid-cols-[1fr_380px]">
        <div className="flex flex-col gap-8">
          {view.about && (
            <section>
              <h2 className="text-lg font-semibold text-fg">About {view.sideName}</h2>
              <p className="mt-2 whitespace-pre-line text-sm text-muted">{view.about}</p>
            </section>
          )}

          {view.cap !== null && (
            <section data-testid="places">
              <h2 className="text-lg font-semibold text-fg">{short} places</h2>
              <div className="mt-2 rounded-control border border-line bg-raised p-4">
                <p className="font-medium text-fg">
                  {view.placesLeft} {view.placesLeft === 1 ? 'place' : 'places'} left on {short}
                </p>
                <div className="mt-3 h-1.5 overflow-hidden rounded-full bg-line">
                  <div
                    className="h-full rounded-full bg-ok"
                    style={{ width: `${Math.min(100, Math.round((view.taken / Math.max(1, view.cap)) * 100))}%` }}
                  />
                </div>
                <p className="mt-2 text-xs text-muted">
                  {view.taken} of {view.cap} taken
                  {view.waitlistWhenFull && ' · waitlist when full'}
                </p>
              </div>
            </section>
          )}

          {view.ticketUrl && (
            <section>
              <h2 className="text-lg font-semibold text-fg">Your ticket</h2>
              <div className="mt-2 rounded-control border border-line bg-raised p-4">
                <p className="font-medium text-fg">Tickets: buy them from the event</p>
                {/* SAYING THIS PLAINLY MATTERS. Somebody who joins a side and assumes they now
                    have a ticket arrives at a gate without one. */}
                <p className="mt-1 text-sm text-muted">
                  Joining {short} does not sell or hold a ticket.{' '}
                  <a href={view.ticketUrl} className="text-link underline" rel="noreferrer noopener" target="_blank">
                    The event's ticket page
                  </a>
                </p>
              </div>
            </section>
          )}

          <section>
            <h2 className="text-lg font-semibold text-fg">The event</h2>
            <p className="mt-2 text-sm text-muted">
              The field runs the rules, the waiver and the gate.{' '}
              {short} is BLUFOR; you play against OPFOR.
            </p>
          </section>
        </div>

        <aside className="rounded-control border border-line bg-panel p-5" data-testid="join-form">
          {/* NO "JOIN RAVEN" HEADING OVER "YOU JOINED RAVEN". Somebody already on the side,
              or waiting, is not being asked to sign up, and a sign-up heading above their own
              state reads as though the join did not take. */}
          {!states && <h2 className="text-lg font-semibold text-fg">Join {short}</h2>}
          {!states && view.isOpen && (
            <p className="mt-2 text-sm text-muted">
              One account for BLUFOR Planning and BLUFOR Tracking. New or returning: use the email
              you signed up with.
            </p>
          )}

          {/* A STATE REPLACES THE FORM. Showing somebody who is already on the side a form to
              join it again is how a person ends up unsure whether their place is real. */}
          {states ? (
            states
          ) : (
            <JoinForm
              slug={slug}
              sideName={short}
              isOpen={view.isOpen}
              invitedBy={view.invitedBy}
              onJoined={() => { void get<MyJoinState>(`/join/${slug}/me`).then(setMine).catch(() => { setMine(null) }) }}
            />
          )}

          {/* P04 (#1385): a player on the side gets their page and the app, as the board draws it. Not for
              somebody waiting or on the waitlist: they are not on the side yet, and the app would be empty. */}
          {mine?.status === 'OnTheSide' && mine.planId && (
            <>
              <Link
                to={`/plans/${mine.planId}/home`}
                className="mt-4 block rounded-chip bg-button px-4 py-2.5 text-center text-sm font-medium text-ink no-underline"
                data-testid="open-my-page"
              >
                Open my {short} page
              </Link>
              <GetTrackingCard side={short} leader={view.invitedBy ?? 'a leader'} sent={mine.sentToTracking} />
            </>
          )}

          {/* WHO SEES WHAT, said before anybody types anything. A player handing over a name and
              a callsign deserves to know where each one goes, while they can still decide.
              Not shown to somebody who has already decided. */}
          {!states && (
          <p className="mt-5 text-xs text-muted" data-testid="who-sees-what">
            Players on {short} see your name, callsign, team and squad. {short}'s
            co-leaders and your unit leaders see your email. OPFOR sees nothing.
          </p>
          )}
        </aside>
      </div>
    </main>
  )
}
