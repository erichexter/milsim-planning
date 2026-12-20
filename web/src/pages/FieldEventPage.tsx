import { useState, type ReactNode } from 'react'
import { Link, useParams } from 'react-router'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowLeftRight, BookOpen, ChevronLeft, Link2, Map as MapIcon, Play, Radio } from 'lucide-react'
import { Button, Card, Note } from '@/components/ui'
import { ApiError, NetworkError, get, post, type BalanceDone, type EventSide, type FieldEventPage as EventPage } from '@/lib/api'
import { briefingLine, daysToGo, eventSubtitle, friendsLine, hoursLine, mapLine, radioLine, sendLine, shortDay, walkUpsExpected } from '@/lib/fieldEvents'
import { cn } from '@/lib/utils'
import { signUpPath } from '@/lib/signUp'

/**
 * The event page, K02 (#1089, path B). Both sides of one field event on one page: the head count,
 * the sides and their squads with "Auto-balance", and cards that open each tool. The organizer owns
 * both sides, so "Send to Tracking" sends both games at once.
 *
 * The cards open the FIRST side's own pages (briefing, map, radio). Each side is an ordinary plan, so
 * those pages need no change; the second side has the same links from its own plan.
 */
export function FieldEventPage() {
  const { fieldId = '', eventId = '' } = useParams()
  const qc = useQueryClient()
  const key = ['field-event', eventId]
  const ev = useQuery({ queryKey: key, queryFn: () => get<EventPage>(`/field-events/${eventId}`) })
  const [balanced, setBalanced] = useState<BalanceDone | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [reviewing, setReviewing] = useState(false)
  const [copied, setCopied] = useState(false)

  if (ev.isPending) return <main className="mx-auto w-full max-w-[1160px] px-4 pt-10 text-muted md:px-6">Loading the event…</main>
  if (ev.isError) {
    const gone = ev.error instanceof ApiError && (ev.error.status === 404 || ev.error.status === 403)
    return (
      <main className="mx-auto w-full max-w-[1160px] px-4 pt-10 md:px-6">
        <Note tone="error">{gone ? 'This event does not exist, or you do not lead both of its sides.' : 'The event did not load. Try again.'}</Note>
      </main>
    )
  }
  const e = ev.data
  const first = e.sides[0]
  const signedUp = e.sides.reduce((n, s) => n + s.players, 0)
  const places = e.sides.every((s) => s.cap != null) ? e.sides.reduce((n, s) => n + (s.cap ?? 0), 0) : null
  const notInSquad = e.sides.reduce((n, s) => n + s.notInSquad, 0)
  const sent = e.sides.some((s) => s.send !== 'notSent')
  const hours = hoursLine(e.startsAtTime, e.endsAtTime)

  async function run(work: () => Promise<void>) {
    setError(null)
    setBusy(true)
    try {
      await work()
    } catch (err) {
      setError(err instanceof ApiError || err instanceof NetworkError ? err.message : 'That did not work. Try again.')
    } finally {
      setBusy(false)
    }
  }

  const balance = () => run(async () => {
    const done = await post<BalanceDone>(`/field-events/${eventId}/balance`)
    setBalanced(done)
    qc.setQueryData(key, done.event)
  })

  const sendBoth = (when: 'now' | 'evening') => run(async () => {
    await post(`/field-events/${eventId}/send`, { when })
    setReviewing(false)
    await qc.invalidateQueries({ queryKey: key })
  })

  /* K03 (#1090). Before publish the button publishes; after it, K02's "Copy sign-up link". Publishing emails
     last year's players once, when K01's box was ticked; the server makes sure a second press emails nobody. */
  const publish = () => run(async () => {
    await post(`/field-events/${eventId}/publish-sign-up`)
    await qc.invalidateQueries({ queryKey: key })
  })
  const signUpUrl = `${window.location.origin}/plan${signUpPath(eventId)}`   // the router's basename (main.tsx)
  const copyLink = () => run(async () => {
    await navigator.clipboard.writeText(signUpUrl)
    setCopied(true)
  })

  return (
    <div data-testid="field-event-page" className="mx-auto flex w-full max-w-[1440px]">
      <aside className="hidden w-[248px] shrink-0 border-r border-line px-5 pt-6 lg:block">
        {fieldId && (
          <Link to={`/fields/${fieldId}`} className="flex items-center gap-1 text-[14px] text-muted no-underline hover:text-fg">
            <ChevronLeft size={16} aria-hidden /> {e.fieldName ?? 'The field'}
          </Link>
        )}
        <div className="mt-3 text-[17px] font-bold">{e.name}</div>
        <div className="text-[13px] text-muted">{[shortDay(e.startsOn), hours].filter(Boolean).join(' · ')}</div>
        {e.signUpPublishedAt && (
          <span className="mt-3 inline-flex items-center gap-1.5 rounded-full bg-info-bg px-2.5 py-0.5 text-[12px] font-bold uppercase tracking-wide text-link">
            <span aria-hidden>●</span> Sign-up open
          </span>
        )}
        <nav className="mt-6 space-y-1 text-[15px]">
          <span className="block rounded-control border border-line bg-raised px-3 py-2 font-semibold">Event</span>
          <a href="#sides" className="block px-3 py-2 text-muted no-underline hover:text-fg">Sides and squads</a>
          <Link to={`/plans/${first.planId}/briefing`} className="block px-3 py-2 text-muted no-underline hover:text-fg">Briefing (one page)</Link>
          <Link to={`/plans/${first.planId}/map`} className="block px-3 py-2 text-muted no-underline hover:text-fg">Field map</Link>
          <Link to={`/plans/${first.planId}/radio`} className="block px-3 py-2 text-muted no-underline hover:text-fg">Radio (optional)</Link>
        </nav>
      </aside>

      <main className="min-w-0 flex-1 px-4 pb-16 pt-8 md:px-10 md:pt-12">
        <div className="flex flex-wrap items-start justify-between gap-3">
          <div className="min-w-0">
            <h1 className="m-0 text-[28px] font-bold">{e.name}</h1>
            <p className="m-0 mt-1 text-[15px] text-muted">{eventSubtitle(e)}</p>
          </div>
          {e.signUpPublishedAt ? (
            <div className="flex flex-col items-end gap-1" data-testid="sign-up-link">
              <Button variant="ghost" onClick={copyLink} disabled={busy}>
                <Link2 size={18} aria-hidden /> {copied ? 'Link copied' : 'Copy sign-up link'}
              </Button>
              <Link to={signUpPath(eventId)} className="text-[14px] text-link no-underline hover:underline">Open the sign-up page</Link>
            </div>
          ) : (
            <Button variant="ghost" onClick={publish} disabled={busy} data-testid="publish-sign-up">
              <Link2 size={18} aria-hidden /> Publish sign-up
            </Button>
          )}
        </div>

        <div className="mt-6 grid gap-4 sm:grid-cols-3">
          <Stat label="Signed up" value={String(signedUp)} sub={places != null ? `of ${places} places` : 'no cap'} />
          <Stat
            label="Walk-ups expected"
            value={e.walkUpsLastYear != null ? `~${walkUpsExpected(e.walkUpsLastYear)}` : '–'}
            sub={e.walkUpsLastYear != null ? `last year: ${e.walkUpsLastYear}` : 'they go to the smaller side'}
          />
          <Stat label="Days to go" value={String(daysToGo(e.startsOn, new Date()))} sub={shortDay(e.startsOn)} />
        </div>

        <Card className="mt-5 p-5" data-testid="event-sides" id="sides">
          <div className="flex flex-wrap items-start justify-between gap-3">
            <div>
              <h2 className="m-0 text-[18px] font-bold">Sides</h2>
              <p className="m-0 mt-1 text-[14px] text-muted">You assign sides; players only say who they want to play with.</p>
            </div>
            <Button variant="ghost" onClick={balance} disabled={busy || sent}>
              <ArrowLeftRight size={18} aria-hidden /> Auto-balance
            </Button>
          </div>
          <div className="mt-5 grid gap-6 md:grid-cols-2">
            {e.sides.map((s) => <SideColumn key={s.planId} side={s} />)}
          </div>
          <p className="m-0 mt-5 text-[14px] text-muted" data-testid="friends-line">{friendsLine(balanced, notInSquad)}</p>
        </Card>

        {error && <Note tone="error" className="mt-4">{error}</Note>}

        <div className="mt-5 grid gap-4 md:grid-cols-2">
          <ToolCard icon={<BookOpen size={20} aria-hidden />} title="Briefing" sub={briefingLine(e.briefing)}
            action={<Link to={`/plans/${first.planId}/briefing`} className="text-link no-underline hover:underline">Edit</Link>} />
          <ToolCard icon={<MapIcon size={20} aria-hidden />} title="Field map" sub={mapLine(e.fieldName, e.map)}
            action={<Link to={`/plans/${first.planId}/map`} className="text-link no-underline hover:underline">Open</Link>} />
          <ToolCard icon={<Radio size={20} aria-hidden />} title="Radio" sub={radioLine(e.radioNets)}
            action={<Link to={`/plans/${first.planId}/radio`} className="text-link no-underline hover:underline">{e.radioNets === 0 ? 'Add' : 'Open'}</Link>} />
          <ToolCard icon={<Play size={20} aria-hidden />} title="Send to Tracking" sub={sendLine(e.sides)} testId="send-card"
            action={!sent && <button type="button" className="bg-transparent p-0 text-[15px] text-link hover:underline" onClick={() => setReviewing((r) => !r)}>Review</button>} />
        </div>

        {reviewing && !sent && (
          <Card className="mt-4 p-5" data-testid="send-review">
            <h2 className="m-0 text-[18px] font-bold">Send both sides to BLUFOR Tracking</h2>
            <p className="m-0 mt-1 text-[14px] text-muted">
              One game for each side. You send both, so you own both games. Each side is checked first; if one is not ready, nothing is sent.
            </p>
            <ul className="m-0 mt-4 list-none space-y-2 p-0">
              {e.sides.map((s) => (
                <li key={s.planId} className="flex flex-wrap items-center justify-between gap-2 text-[15px]">
                  <span><span className="font-semibold">{s.name}</span> · {s.players} {s.players === 1 ? 'player' : 'players'}</span>
                  <Link to={`/plans/${s.planId}/send`} className="text-link no-underline hover:underline">Open {s.name}'s check</Link>
                </li>
              ))}
            </ul>
            <div className="mt-5 flex flex-wrap gap-3">
              <Button onClick={() => sendBoth('evening')} disabled={busy}>Send both the evening before</Button>
              <Button variant="ghost" onClick={() => sendBoth('now')} disabled={busy}>Send both now</Button>
            </div>
          </Card>
        )}
      </main>
    </div>
  )
}

function Stat({ label, value, sub }: { label: string; value: string; sub: string }) {
  return (
    <Card className="p-5">
      <div className="text-[12px] font-semibold uppercase tracking-wide text-muted">{label}</div>
      <div className="mt-1 text-[28px] font-bold">{value}</div>
      <div className="text-[14px] text-muted">{sub}</div>
    </Card>
  )
}

function SideColumn({ side }: { side: EventSide }) {
  return (
    <section aria-label={side.name}>
      <h3 className="m-0 flex items-center gap-3 text-[17px] font-bold">
        <span className="h-6 w-1 rounded-full" style={{ background: side.color ?? 'currentColor' }} aria-hidden />
        {side.name} · {side.players} {side.players === 1 ? 'player' : 'players'}
      </h3>
      {side.squads.length === 0 ? (
        <p className="m-0 mt-3 text-[14px] text-muted">No squads yet. Auto-balance makes squads of eight.</p>
      ) : (
        <ul className="m-0 mt-3 grid list-none grid-cols-2 gap-3 p-0 sm:grid-cols-3">
          {side.squads.map((q) => (
            <li key={q.id} className={cn('rounded-control border border-line bg-ink px-3 py-2.5 font-mono text-[14px]')}>
              {q.name}&nbsp; {q.players}
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}

function ToolCard({ icon, title, sub, action, testId }: { icon: ReactNode; title: string; sub: string; action: ReactNode; testId?: string }) {
  return (
    <Card className="flex items-center gap-4 p-5" data-testid={testId}>
      <span className="flex h-10 w-10 shrink-0 items-center justify-center rounded-control border border-line bg-ink">{icon}</span>
      <div className="min-w-0 flex-1">
        <div className="text-[16px] font-semibold">{title}</div>
        <div className="text-[14px] text-muted">{sub}</div>
      </div>
      {action}
    </Card>
  )
}
