import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ExternalLink, Info, Mail, RefreshCw } from 'lucide-react'
import { SendChangesDialog } from './SendChangesDialog'
import { Button, Card, Note } from '@/components/ui'
import { MailOffer, MarkTracker } from '@/components/MarkTracker'
import { memberName } from '@/lib/trackers'
import { ApiError, api, get, type TrackingStatusView } from '@/lib/api'
import { trackingGameUrl } from '@/lib/trackingWeb'

const KIND_WORD: Record<TrackingStatusView['pending'][number]['kind'], string> = {
  schedule: 'schedule',
  roster: 'roster',
  units: 'units',
  map: 'map',
  briefing: 'briefing',
}

/** "Sat Dec 12, 09:00" in the plan's own zone, as the board writes it. */
function when(iso: string | null, zone: string | null): string {
  if (!iso) return ''
  const d = new Date(iso)
  const opts: Intl.DateTimeFormatOptions = { weekday: 'short', month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false, timeZone: zone || undefined }
  try {
    return d.toLocaleString('en-US', opts).replace(',', '').replace(/^(\w+) (\w+ \d+) (.*)$/, '$1 $2, $3')
  } catch {
    return d.toLocaleString('en-US', { ...opts, timeZone: undefined }).replace(',', '')
  }
}

/**
 * G03, the side in BLUFOR Tracking (#1056).
 *
 * Before game day this shows only what Tracking really has: the roster it holds, the mails Planning sent and
 * how many emails are not confirmed. It never shows "signed in". Tracking binds an account at check-in, so
 * that number is near zero before the game and reads as "nobody came" (review 2 M6). The server leaves the
 * check-in count out until game day; this page draws what it is given and makes no number of its own.
 */
export function TrackingPage() {
  const { planId = '' } = useParams()
  const [reviewing, setReviewing] = useState(false)   // before every early return: a hook must run on every render
  const status = useQuery({
    queryKey: ['send-tracking', planId],
    queryFn: () => get<TrackingStatusView>(`/plans/${planId}/send/tracking`),
    enabled: !!planId,
    retry: false,
  })

  if (status.isError) {
    const noAccess = status.error instanceof ApiError && (status.error.status === 403 || status.error.status === 404)
    return (
      <main className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-8 md:px-6">
        <Note tone="error">{noAccess ? 'Only the faction leader and co-leaders can see this.' : 'This could not be loaded. Try again in a moment.'}</Note>
      </main>
    )
  }
  if (!status.data) return <div className="h-40" aria-busy="true" aria-label="Loading Tracking" data-testid="tracking-loading" />
  const s = status.data

  if (!s.sent) {
    return (
      <main className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-8 md:px-6" data-testid="tracking-page">
        <h1 className="m-0 text-[28px] font-bold leading-tight">{s.sideName} is not in BLUFOR Tracking yet</h1>
        <p className="mt-2 text-[15px] text-muted">Send the side first. Then this page shows what Tracking has.</p>
        <Link to={`/plans/${planId}/send`} className="mt-4 inline-block text-link">Go to Send to Tracking</Link>
      </main>
    )
  }

  const changes = s.pending.reduce((n, p) => n + p.count, 0)
  const live = s.stateWord === 'Live in Tracking'

  return (
    <main className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-6 md:px-6 md:pt-8" data-testid="tracking-page">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="m-0 text-[28px] font-bold leading-tight md:text-[32px]">{s.sideName} in BLUFOR Tracking</h1>
          <p className="mt-2 text-[15px] text-muted" data-testid="tracking-sub">
            {s.sentAt && <>Sent {when(s.sentAt, s.timeZone)}. </>}
            {s.gameName && <>{s.gameName}</>}
            {s.startsAt && <>, game starts {when(s.startsAt, s.timeZone)}</>}
          </p>
          <span
            className={`mt-2 inline-flex items-center gap-1.5 text-[12px] font-bold uppercase tracking-wide ${live ? 'text-warn' : 'text-ok'}`}
            data-testid="state-word"
          >
            <span className={`h-1.5 w-1.5 rounded-full ${live ? 'bg-warn' : 'bg-ok'}`} aria-hidden /> {s.stateWord}
          </span>
        </div>
        {/* Same origin as Planning: Tracking web lives at /airsoft. It opens this side's game, not the Games list (#1372). */}
        <a href={trackingGameUrl(s.trackingEventId)} className="inline-flex items-center gap-2 rounded-control bg-link px-4 py-2.5 text-[15px] font-semibold text-white no-underline">
          <ExternalLink size={16} aria-hidden /> Open in Tracking
        </a>
      </div>

      {s.read === 'unavailable' && (
        <Note tone="warn" className="mt-5">
          <span data-testid="read-problem">{s.readProblem} Planning&rsquo;s own numbers are shown below.</span>
        </Note>
      )}

      {changes > 0 && !s.planEnded && (
        <Card className="mt-5 flex flex-wrap items-center justify-between gap-3 border-warn bg-warn-bg p-4" data-testid="pending">
          <div>
            <div className="flex items-center gap-2 text-[16px] font-bold">
              <RefreshCw size={16} aria-hidden /> {changes === 1 ? '1 change is' : `${changes} changes are`} not in Tracking yet
            </div>
            <div className="mt-1 text-[13px] text-muted">{s.pending.map((p) => `${p.count} ${KIND_WORD[p.kind]}`).join(' · ')}</div>
          </div>
          {/* G06 (#1064): the list of changes. Changes to players send (#1065); the rest send in #1066, and the dialog says so. */}
          <Button onClick={() => setReviewing(true)} data-testid="review-and-send">Review and send</Button>
        </Card>
      )}

      {reviewing && <SendChangesDialog planId={planId} onClose={() => setReviewing(false)} />}

      <div className="mt-5 grid gap-5 md:grid-cols-2">
        <WalkUp s={s} />
        <Players s={s} planId={planId} />
      </div>
      {s.coverage && <Squads c={s.coverage} planId={planId} />}
    </main>
  )
}

/**
 * Squads with a tracker (#1207). When the side says one per squad, or leaders only, the question is "which
 * squads have somebody running Tracking", not "which players signed in". A squad with none shows its leader,
 * who is the person to ask.
 */
function Squads({ c, planId }: { c: NonNullable<TrackingStatusView['coverage']>; planId: string }) {
  const qc = useQueryClient()
  const [error, setError] = useState('')
  const [offer, setOffer] = useState<{ id: string; name: string } | null>(null)
  // The same call as G05. The server decides who may mark (leaders only): anyone else gets 404 and never sees this page.
  const mark = useMutation({
    mutationFn: (a: { id: string; isTracker: boolean }) => api(`/plans/${planId}/send/trackers/${a.id}`, { method: 'PUT', body: JSON.stringify({ isTracker: a.isTracker }) }),
    onSuccess: (_d, a) => { setError(''); setOffer(a.isTracker ? { id: a.id, name: memberName(c.squads, a.id) } : null); qc.invalidateQueries({ queryKey: ['send-tracking', planId] }) },
    onError: (e) => setError(e instanceof ApiError ? e.message : 'The mark did not save. Try again in a minute.'),
  })
  const none = c.squads.filter((q) => !q.covered)
  return (
    <Card className="mt-5 p-5 md:p-6" data-testid="squads">
      <h2 className="m-0 text-[18px] font-bold">Squads with a tracker</h2>
      <p className="mt-1 text-[13.5px] text-muted">
        {c.basis === 'tracking' ? 'From the roster in BLUFOR Tracking' : 'From Planning’s roster. Tracking could not be read.'}
      </p>
      <div className="mt-3 flex items-baseline gap-3">
        <span className="text-[44px] font-bold leading-none" data-testid="squads-covered">{c.covered} of {c.total}</span>
        <span className="text-[14px] text-muted">squads have a tracker</span>
      </div>
      {none.length > 0 && (
        <ul className="m-0 mt-4 list-none p-0 text-[14.5px]" data-testid="squads-none">
          {none.map((q) => (
            <li key={q.squadId} className="border-l-[3px] border-warn py-1 pl-3">
              <span className="font-semibold">{q.squad}</span>
              <span className="text-muted"> · {q.platoon} · {q.leader ? `ask ${q.leader}` : 'no squad leader yet'}</span>
              <div className="mt-1 flex flex-wrap items-center gap-2 empty:hidden">
                <MarkTracker q={q} busy={mark.isPending} onMark={(id, isTracker) => mark.mutate({ id, isTracker })} />
              </div>
            </li>
          ))}
        </ul>
      )}
      <MailOffer planId={planId} offer={offer} onDone={() => setOffer(null)} />
      {error && <p role="alert" className="mt-2 text-[13px] text-err" data-testid="squads-error">{error}</p>}
    </Card>
  )
}

function CopyLink({ url }: { url: string }) {
  const [done, setDone] = useState(false)
  return (
    <button
      type="button"
      className="rounded-tag border border-line px-2 py-1 text-[13px] font-semibold"
      onClick={() => { void navigator.clipboard?.writeText(url).then(() => setDone(true)) }}
    >
      {done ? 'Copied' : 'Copy link'}
    </button>
  )
}

function WalkUp({ s }: { s: TrackingStatusView }) {
  const w = s.walkUp
  return (
    <Card className="p-5 md:p-6" data-testid="walk-up">
      <h2 className="m-0 text-[18px] font-bold">{s.sideName} walk-up code</h2>
      <p className="mt-1 text-[13.5px] text-muted">Players on the roster don&rsquo;t need it: they sign in with their email.</p>
      {w ? (
        <div className="mt-4 border-l-[3px] border-link pl-3" data-testid="walk-up-code">
          <div className="text-[15px] font-semibold">Invite code{w.hint ? <span className="ml-2 font-mono text-[14px] text-muted">{w.hint}</span> : null}</div>
          {w.joinUrl ? (
            <div className="mt-2 flex flex-wrap items-center gap-2" data-testid="walk-up-link">
              <code className="break-all font-mono text-[14px]">{w.joinUrl}</code>
              <CopyLink url={w.joinUrl} />
            </div>
          ) : null}
          <div className="text-[13px] text-muted">
            Until {when(w.expiresAt, s.timeZone)} · {w.uses} of {w.maxUses} uses{w.usable ? '' : ' · not usable now'}
          </div>
        </div>
      ) : (
        <p className="mt-4 text-[13.5px] text-muted" data-testid="walk-up-none">
          {s.read === 'ok' ? 'No walk-up code is live.' : 'The code could not be read from Tracking.'}
        </p>
      )}
      <p className="mt-4 border-t border-line pt-4 text-[13.5px] text-muted">
        {w && !w.joinUrl ? <>This code was made before Planning kept the link, so only its last characters show. Make a new one in Tracking if you need the link. </> : null}
        Code joiners pick a callsign in the app and arrive with no squad.
        Place them in Tracking, or add them to the roster here and send an update.
      </p>
    </Card>
  )
}

function Players({ s, planId }: { s: TrackingStatusView; planId: string }) {
  const qc = useQueryClient()
  const [who, setWho] = useState('')
  const [result, setResult] = useState<{ ok: boolean; text: string } | null>(null)
  const resend = useMutation({
    mutationFn: (id: string) => api(`/plans/${planId}/send/emails/${id}/resend`, { method: 'POST' }),
    onSuccess: () => {
      setResult({ ok: true, text: 'The email went out again.' })
      qc.invalidateQueries({ queryKey: ['send-tracking', planId] })
    },
    onError: (e) => setResult({ ok: false, text: e instanceof ApiError ? e.message : 'The email did not go out. Try again in a minute.' }),
  })

  return (
    <Card className="p-5 md:p-6" data-testid="players">
      <h2 className="m-0 text-[18px] font-bold">Players in Tracking</h2>
      {/* The server sends gameDay only once Tracking counts check-ins. The same signal drives the note below, so the two cannot disagree. */}
      <p className="mt-1 text-[13.5px] text-muted" data-testid="players-subtitle">From BLUFOR Tracking · {s.gameDay ? 'game day' : 'before game day'}</p>

      <div className="mt-3 flex items-baseline gap-3">
        <span className="text-[44px] font-bold leading-none" data-testid="in-tracking">{s.inTracking ?? '–'}</span>
        <span className="text-[14px] text-muted">on {s.sideName}&rsquo;s roster in Tracking</span>
      </div>

      <dl className="m-0 mt-4 grid grid-cols-[1fr_auto] gap-x-4 gap-y-2 text-[14.5px]">
        <dt className="border-l-[3px] border-ok pl-3">Emailed by Planning</dt>
        <dd className="m-0 font-semibold" data-testid="emailed">{s.emailed}</dd>
        <dt className="border-l-[3px] border-warn pl-3">Email not confirmed yet (sent with no role)</dt>
        <dd className="m-0 font-semibold" data-testid="not-confirmed">{s.notConfirmed}</dd>
      </dl>

      {s.gameDay ? (
        <p className="mt-4 text-[14.5px]" data-testid="checked-in">
          <span className="font-semibold">{s.gameDay.checkedIn} of {s.gameDay.total}</span> checked in
        </p>
      ) : (
        <div className="mt-4 flex gap-2 rounded-control border border-link p-3 text-[13px]" data-testid="no-signin-note">
          <Info size={15} className="mt-0.5 shrink-0 text-link" aria-hidden />
          <span>Tracking counts a player as &ldquo;checked in&rdquo; only on game day. Sign-ins and map downloads before that are not reported, so we don&rsquo;t show them.</span>
        </div>
      )}

      <div className="mt-4">
        <label htmlFor="resend-who" className="flex items-center gap-2 text-[14px] font-semibold">
          <Mail size={15} aria-hidden /> Resend our email to one player
        </label>
        <div className="mt-2 flex gap-2">
          <select id="resend-who" value={who} onChange={(e) => { setWho(e.target.value); setResult(null) }} className="min-w-0 flex-1 rounded-control border border-line bg-bg px-3 py-2 text-[14px]">
            <option value="">Pick a player</option>
            {s.players.map((p) => (
              <option key={p.playerId} value={p.playerId}>{p.callsign ? `${p.callsign} · ${p.name}` : p.name}{p.email === 'failed' ? ' (not emailed)' : ''}</option>
            ))}
          </select>
          <Button disabled={!who || resend.isPending} onClick={() => resend.mutate(who)} data-testid="resend">Resend</Button>
        </div>
        {result && (
          <p role={result.ok ? 'status' : 'alert'} className={`mt-2 text-[13px] ${result.ok ? 'text-ok' : 'text-err'}`} data-testid="resend-result">{result.text}</p>
        )}
      </div>
    </Card>
  )
}
