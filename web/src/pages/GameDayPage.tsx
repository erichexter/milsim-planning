import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { useMutation, useQuery } from '@tanstack/react-query'
import { MoreHorizontal, Search } from 'lucide-react'
import { Card, Note } from '@/components/ui'
import { MailOffer, MarkTracker } from '@/components/MarkTracker'
import { memberName } from '@/lib/trackers'
import { useQueryClient } from '@tanstack/react-query'
import { ApiError, api, get, type GameDayRow, type GameDayView, type SquadCoverageRow } from '@/lib/api'
import { trackingGameUrl } from '@/lib/trackingWeb'

type Tab = 'notCheckedIn' | 'checkedIn' | 'all'

const STATE_WORD: Record<GameDayRow['state'], { text: string; cls: string }> = {
  noAccount: { text: 'No account yet', cls: 'text-warn' },
  notCheckedIn: { text: 'Not checked in', cls: 'text-warn' },
  checkedIn: { text: 'Checked in', cls: 'text-ok' },
}

/** "Sat 06:30" from the plan's own date and gate time. Both are local to the plan, so no zone maths. */
function gateLine(day: string | null, gate: string | null): string {
  if (!day) return 'Gate opens on game day'
  const weekday = new Date(`${day}T12:00:00Z`).toLocaleDateString('en-US', { weekday: 'short', timeZone: 'UTC' })
  return gate ? `Gate opens ${weekday} ${gate.slice(0, 5)}` : `Game day is ${weekday} ${new Date(`${day}T12:00:00Z`).toLocaleDateString('en-US', { month: 'short', day: 'numeric', timeZone: 'UTC' })}`
}

/** "06:42" in the plan's own zone, or the zone-free time when the zone is unknown. */
function gateTime(iso: string, zone: string | null): string {
  const d = new Date(iso)
  try {
    return d.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit', timeZone: zone ?? 'UTC' })
  } catch {
    return d.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit', timeZone: 'UTC' })
  }
}

/**
 * G05, game day: who checked in to BLUFOR Tracking (#1069).
 *
 * The server sends rows and counts only from the plan's game day (review 2 M6). Before that it sends null,
 * so this page has nothing to draw and shows the X02 empty state: no button, because there is nothing to do.
 * Every number here is Tracking's. The page computes none of its own, except the tab counts, which are the
 * lengths of the lists it was given.
 */
export function GameDayPage() {
  const { planId = '' } = useParams()
  const [tab, setTab] = useState<Tab>('notCheckedIn')
  const [q, setQ] = useState('')
  const [unit, setUnit] = useState('')
  const [menu, setMenu] = useState<string | null>(null)
  const [result, setResult] = useState<{ ok: boolean; text: string } | null>(null)
  const [offer, setOffer] = useState<{ id: string; name: string } | null>(null)

  const qc = useQueryClient()
  const view = useQuery({
    queryKey: ['game-day', planId],
    queryFn: () => get<GameDayView>(`/plans/${planId}/send/game-day`),
    enabled: !!planId,
    retry: false,
  })
  const resend = useMutation({
    mutationFn: (id: string) => api(`/plans/${planId}/send/emails/${id}/resend`, { method: 'POST' }),
    onSuccess: () => setResult({ ok: true, text: 'The email went out again.' }),
    onError: (e) => setResult({ ok: false, text: e instanceof ApiError ? e.message : 'The email did not go out. Try again in a minute.' }),
  })

  const mark = useMutation({
    mutationFn: (a: { id: string; isTracker: boolean }) => api(`/plans/${planId}/send/trackers/${a.id}`, { method: 'PUT', body: JSON.stringify({ isTracker: a.isTracker }) }),
    onSuccess: (_d, a) => { setOffer(a.isTracker ? { id: a.id, name: memberName(v?.coverage?.squads ?? [], a.id) } : null); qc.invalidateQueries({ queryKey: ['game-day', planId] }) },
    onError: (e) => setResult({ ok: false, text: e instanceof ApiError ? e.message : 'The mark did not save. Try again in a minute.' }),
  })

  const shell = 'mx-auto w-full max-w-[1120px] px-4 pb-16 pt-6 md:px-6 md:pt-8'
  if (view.isError) {
    const noAccess = view.error instanceof ApiError && (view.error.status === 403 || view.error.status === 404)
    return (
      <main className={shell}>
        <Note tone="error">{noAccess ? 'Only the faction leader and co-leaders can see this.' : 'This could not be loaded. Try again in a moment.'}</Note>
      </main>
    )
  }
  if (!view.data) return <div className="h-40" aria-busy="true" aria-label="Loading game day" data-testid="game-day-loading" />
  const v = view.data

  if (!v.sent) {
    return (
      <main className={shell} data-testid="game-day-page">
        <h1 className="m-0 text-[28px] font-bold leading-tight">{v.sideName} is not in BLUFOR Tracking yet</h1>
        <p className="mt-2 text-[15px] text-muted">Send the side first. Game day shows who checked in to Tracking.</p>
        <Link to={`/plans/${planId}/send`} className="mt-4 inline-block text-link">Go to Send to Tracking</Link>
      </main>
    )
  }

  if (!v.gameDay) {
    return (
      <main className={shell} data-testid="game-day-page">
        <h1 className="m-0 text-[28px] font-bold leading-tight md:text-[32px]">Game day</h1>
        <Card className="mt-5 max-w-[440px] p-6" data-testid="game-day-empty">
          <h2 className="m-0 text-[18px] font-bold" data-testid="gate-line">{gateLine(v.day, v.gateOpensAt)}</h2>
          <p className="mt-2 text-[14px] text-muted">Who checked in to Tracking shows here on game day.</p>
        </Card>
      </main>
    )
  }

  const units = [...new Set(v.rows.map((r) => r.unit).filter((u): u is string => !!u))].sort()
  const needle = q.trim().toLowerCase()
  const inTab = (r: GameDayRow) => (tab === 'all' ? true : tab === 'checkedIn' ? r.state === 'checkedIn' : r.state !== 'checkedIn')
  const shown = v.rows.filter(
    (r) => inTab(r) && (!unit || r.unit === unit) && (!needle || r.callsign.toLowerCase().includes(needle) || r.name.toLowerCase().includes(needle)),
  )
  const tabs: { id: Tab; label: string; n: number | null }[] = [
    { id: 'notCheckedIn', label: 'Not checked in', n: v.notCheckedIn },
    { id: 'checkedIn', label: 'Checked in', n: v.checkedIn },
    { id: 'all', label: 'All', n: v.total },
  ]

  return (
    <main className={shell} data-testid="game-day-page">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="m-0 text-[28px] font-bold leading-tight md:text-[32px]">Game day</h1>
          <p className="mt-2 text-[15px] text-muted">{v.gameName}{v.gameState ? ` · ${v.gameState === 'Active' ? 'Live' : v.gameState} in Tracking` : ''} · from Tracking</p>
        </div>
      </div>

      {v.read === 'unavailable' ? (
        <Note tone="warn" className="mt-5"><span data-testid="read-problem">{v.readProblem}</span></Note>
      ) : v.coverage ? (
        <>
          <div className="mt-5 grid grid-cols-2 gap-3" data-testid="counts">
            <Stat label="Squads with a tracker" n={null} text={`${v.coverage.covered} of ${v.coverage.total}`} cls={v.coverage.covered === v.coverage.total ? 'text-ok' : 'text-warn'} id="squads-covered" />
            <Stat label="Walk-ups by code" n={v.walkUps} cls="text-link" id="count-walk-ups" />
          </div>
          <Card className="mt-4 relative overflow-x-auto p-0" data-testid="squad-list">
            <ul className="m-0 list-none p-0">
              {v.coverage.squads.map((q) => (
                <SquadLine key={q.squadId} q={q} busy={resend.isPending || mark.isPending}
                  onResend={(id) => resend.mutate(id)} onMark={(id, isTracker) => mark.mutate({ id, isTracker })} />
              ))}
            </ul>
          </Card>
          <MailOffer planId={planId} offer={offer} onDone={() => setOffer(null)} />
          {result && <p role={result.ok ? 'status' : 'alert'} className={`mt-2 text-[13px] ${result.ok ? 'text-ok' : 'text-err'}`} data-testid="resend-result">{result.text}</p>}
          <p className="mt-3 text-[13px] text-muted">
            {v.runners === 'leadersOnly' ? 'This side runs Tracking with squad leaders only.' : 'This side needs at least one tracker in each squad.'} A squad counts when its tracker is in the game in Tracking.
          </p>
        </>
      ) : (
        <>
          <div className={`mt-5 grid grid-cols-1 gap-3 ${v.gateScan ? 'min-[400px]:grid-cols-2 md:grid-cols-4' : 'min-[400px]:grid-cols-3'}`} data-testid="counts">
            <Stat label="Checked in" n={v.checkedIn} cls="text-ok" id="count-checked-in" />
            <Stat label="Not checked in" n={v.notCheckedIn} cls="text-warn" id="count-not-checked-in" />
            <Stat label="Walk-ups by code" n={v.walkUps} cls="text-link" id="count-walk-ups" />
            {v.gateScan && <Stat label="Through the gate" n={v.throughGate ?? null} cls="text-ok" id="count-through-gate" />}
          </div>

          <div className="mt-4 flex flex-wrap items-center gap-3">
            <label className="relative min-w-[220px] flex-1">
              <Search size={16} className="pointer-events-none absolute left-3 top-1/2 -translate-y-1/2 text-muted" aria-hidden />
              <input
                value={q}
                onChange={(e) => setQ(e.target.value)}
                placeholder="Search callsign or name"
                aria-label="Search callsign or name"
                className="w-full rounded-control border border-line bg-bg py-2 pl-9 pr-3 text-[14px]"
              />
            </label>
            <select value={unit} onChange={(e) => setUnit(e.target.value)} aria-label="Squad" className="rounded-control border border-line bg-bg px-3 py-2 text-[14px]">
              <option value="">All squads</option>
              {units.map((u) => <option key={u} value={u}>{u}</option>)}
            </select>
          </div>

          <div role="tablist" className="mt-3 flex gap-5 border-b border-line">
            {tabs.map((t) => (
              <button
                key={t.id}
                role="tab"
                aria-selected={tab === t.id}
                onClick={() => setTab(t.id)}
                className={`-mb-px border-b-2 bg-transparent px-1 py-2.5 text-[14px] ${tab === t.id ? 'border-link font-semibold text-fg' : 'border-transparent text-muted'}`}
              >
                {t.label} <span className="ml-1 rounded-full bg-raised px-2 py-0.5 text-[12px]" data-testid={`tab-${t.id}`}>{t.n}</span>
              </button>
            ))}
          </div>

          <Card className="mt-3 relative overflow-x-auto p-0" data-testid="game-day-list">
            <table className="w-full min-w-[640px] border-collapse text-left text-[14px]">
              <thead>
                <tr className="text-[11px] font-bold uppercase tracking-wide text-muted">
                  <th className="px-4 py-3">Player</th><th className="px-4 py-3">Callsign</th><th className="px-4 py-3">Unit</th>
                  <th className="px-4 py-3">Tracking (game day)</th>{v.gateScan && <th className="px-4 py-3">Gate</th>}<th className="w-12 px-2 py-3"><span className="sr-only">Actions</span></th>
                </tr>
              </thead>
              <tbody>
                {shown.map((r) => {
                  const key = r.playerId ?? `t-${r.callsign}`
                  const word = STATE_WORD[r.state]
                  return (
                    <tr key={key} className="border-t border-line" data-testid="game-day-row">
                      <td className="px-4 py-3"><div className="font-semibold">{r.name}</div>{r.detail && <div className="text-[12px] text-muted">{r.detail}</div>}</td>
                      <td className="px-4 py-3 font-mono font-semibold uppercase">{r.callsign}</td>
                      <td className="px-4 py-3">{r.unit ?? '—'}</td>
                      <td className={`px-4 py-3 ${word.cls}`} data-testid="row-state">{word.text}</td>
                      {v.gateScan && (
                        <td className={`px-4 py-3 ${r.gateScannedAt ? 'text-ok' : 'text-muted'}`} data-testid="row-gate">
                          {r.gateScannedAt ? `Through the gate ${gateTime(r.gateScannedAt, v.timeZone)}` : '—'}
                        </td>
                      )}
                      <td className="relative px-2 py-3">
                        {/* 32 px with a mouse (the board asks for at least 24), 44 px on a phone (review 2, Minor 25). */}
                        <button
                          aria-label={`Actions for ${r.callsign}`}
                          aria-expanded={menu === key}
                          onClick={() => { setMenu(menu === key ? null : key); setResult(null) }}
                          className="inline-flex h-11 w-11 items-center justify-center rounded-control bg-transparent text-muted hover:bg-raised md:h-8 md:w-8"
                        >
                          <MoreHorizontal size={18} aria-hidden />
                        </button>
                        {menu === key && (
                          <div role="menu" className="absolute right-2 top-11 z-10 min-w-[220px] rounded-control border border-line bg-raised p-1 shadow-lg">
                            {r.playerId && (
                              <button
                                role="menuitem"
                                disabled={resend.isPending}
                                onClick={() => { resend.mutate(r.playerId!); setMenu(null) }}
                                className="block w-full rounded-chip bg-transparent px-3 py-2 text-left text-[14px] hover:bg-bg"
                              >
                                Resend our email (Planning)
                              </button>
                            )}
                            {/* Same origin as Planning: Tracking web lives at /airsoft. It opens this side's game (#1372). */}
                            <a role="menuitem" href={trackingGameUrl(v.trackingEventId)} className="block rounded-chip px-3 py-2 text-[14px] text-fg no-underline hover:bg-bg">Open in Tracking</a>
                          </div>
                        )}
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
            {shown.length === 0 && <p className="m-0 px-4 py-6 text-[14px] text-muted" data-testid="game-day-none">No players match.</p>}
          </Card>
          {result && <p role={result.ok ? 'status' : 'alert'} className={`mt-2 text-[13px] ${result.ok ? 'text-ok' : 'text-err'}`} data-testid="resend-result">{result.text}</p>}
          <p className="mt-3 text-[13px] text-muted">⋯ = Resend our email (Planning) · Open in Tracking</p>
        </>
      )}

      <Note tone="info" className="mt-6">
        Counts come from Tracking&rsquo;s check-in, which only exists from game day. The event&rsquo;s gate (tickets, waivers, chrono) is not {v.sideName}&rsquo;s.
      </Note>
    </main>
  )
}

/** One squad: covered, or not, with its leader to ask and a way to mark a tracker (#1207). */
function SquadLine({ q, busy, onResend, onMark }: { q: SquadCoverageRow; busy: boolean; onResend: (id: string) => void; onMark: (id: string, isTracker: boolean) => void }) {
  return (
    <li className={`border-t border-line px-4 py-3 first:border-t-0 ${q.covered ? '' : 'border-l-[3px] border-l-warn'}`} data-testid="squad-row" data-covered={q.covered}>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div>
          <span className="font-semibold">{q.squad}</span>
          <span className="text-muted"> · {q.platoon}</span>
        </div>
        <span className={`text-[14px] ${q.covered ? 'text-ok' : 'text-warn'}`} data-testid="squad-state">
          {q.covered ? 'Tracker in the game' : q.leader ? `No tracker · ask ${q.leader}` : 'No tracker · no squad leader yet'}
        </span>
      </div>
      <div className="mt-2 flex flex-wrap items-center gap-2 empty:hidden">
        {!q.covered && q.leaderPlayerId && (
          <button disabled={busy} onClick={() => onResend(q.leaderPlayerId!)} className="rounded-control border border-line bg-transparent px-3 py-1.5 text-[13px]">
            Resend our email to {q.leader}
          </button>
        )}
        <MarkTracker q={q} busy={busy} onMark={onMark} />
      </div>
    </li>
  )
}

function Stat({ label, n, cls, id, text }: { label: string; n: number | null; cls: string; id: string; text?: string }) {
  return (
    <Card className="p-4">
      <div className="text-[11px] font-bold uppercase tracking-wide text-muted">{label}</div>
      <div className={`mt-1 text-[36px] font-bold leading-none ${cls}`} data-testid={id}>{text ?? n ?? '–'}</div>
    </Card>
  )
}
