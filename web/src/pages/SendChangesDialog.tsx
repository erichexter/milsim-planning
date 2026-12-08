import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from 'react-router'
import { AlertTriangle, Clock, MapPin, Map as MapIcon, Pencil, Send, Shield, Users, X, BookOpen } from 'lucide-react'
import { Button, Note } from '@/components/ui'
import { ApiError, get, post, type RosterConflict, type SendChange, type SendChangesView, type SendJobView, type UpdateReview } from '@/lib/api'

/** The kinds of change an update can send. A row the server marks not sendable is shown greyed with no tick box. */
const SENDS_NOW = ['add', 'move', 'role', 'callsign', 'remove', 'start', 'ao', 'grid', 'basemap', 'point', 'zone', 'briefing', 'unitRename']

/** "1st Platoon/1-3 Saber" is "1-3 Saber", as the board writes the buttons. */
const short = (label: string) => (label ? label.slice(label.lastIndexOf('/') + 1) : 'no unit')

/** The icon for a kind of change, as the board draws them. */
function Icon({ kind }: { kind: string }) {
  const props = { size: 18, 'aria-hidden': true, className: 'mt-0.5 shrink-0 text-muted' } as const
  if (kind === 'role') return <Shield {...props} />
  if (kind === 'start') return <Clock {...props} />
  if (kind === 'ao' || kind === 'grid' || kind === 'basemap') return <MapIcon {...props} />
  if (kind === 'briefing') return <BookOpen {...props} />
  if (kind === 'point' || kind === 'zone') return <MapPin {...props} />
  if (kind.startsWith('unit')) return <Pencil {...props} />
  return <Users {...props} />
}

/**
 * G06, "Send changes to Raven's game" (#1064).
 *
 * It lists what changed since the last send, each with a tick, and the number on the button is the number of
 * ticks. A change Tracking cannot take yet (a unit rename) is shown greyed with no tick and is not counted.
 * The list comes from the server, which compares Planning with what the last send left in Tracking, so this
 * draws it and works out nothing of its own.
 *
 * <p>Changes to players send (#1065). A move for a player who was moved in Tracking since the last send is an amber
 * row with no tick: the leader picks "Keep Tracking" or "Use Planning", and with no pick the move is not sent.
 * The map, briefing, points and start send in #1066, so they show unticked, and the button counts only what it sends.
 */
export function SendChangesDialog({ planId, onClose }: { planId: string; onClose: () => void }) {
  const q = useQuery({
    queryKey: ['send-changes', planId],
    queryFn: () => get<SendChangesView>(`/plans/${planId}/send/changes`),
    retry: false,
  })
  const [off, setOff] = useState<Set<string>>(new Set())
  const [choices, setChoices] = useState<Record<string, 'tracking' | 'planning'>>({})
  const qc = useQueryClient()
  const navigate = useNavigate()

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])

  const v = q.data
  // Tracking's roster is read for the conflicts only when there is a move to check and nobody else is sending.
  const hasMove = !!v?.changes.some((c) => c.kind === 'move')
  const review = useQuery({
    queryKey: ['send-changes-review', planId],
    queryFn: () => get<UpdateReview>(`/plans/${planId}/send/changes/review`),
    enabled: hasMove && !v?.lock,
    retry: false,
  })
  const conflicts = new Map<string, RosterConflict>((review.data?.conflicts ?? []).map((c) => [c.key, c]))
  const sendsNow = (c: SendChange) => c.sendable && SENDS_NOW.includes(c.kind)
  // A held move is ticked only once the leader has chosen.
  const isTicked = (c: SendChange) => sendsNow(c) && !off.has(c.key) && (!conflicts.has(c.key) || !!choices[c.key])
  const sending = v ? v.changes.filter(isTicked) : []
  const ticked = sending.length
  const start = useMutation({
    mutationFn: () =>
      post<SendJobView>(`/plans/${planId}/send/update`, {
        keys: sending.map((c) => c.key),
        choices: Object.fromEntries(sending.filter((c) => choices[c.key]).map((c) => [c.key, choices[c.key]])),
      }),
    onSuccess: (job) => {
      qc.setQueryData(['send-job', planId], job)
      qc.invalidateQueries({ queryKey: ['send-changes', planId] })
      qc.invalidateQueries({ queryKey: ['send-tracking', planId] })
      navigate(`/plans/${planId}/send`)
    },
  })
  const toggle = (key: string) => setOff((o) => { const n = new Set(o); if (n.has(key)) n.delete(key); else n.add(key); return n })

  return (
    <>
      <div className="fixed inset-0 z-30 bg-black/60" onClick={onClose} aria-hidden />
      <div
        role="dialog"
        aria-modal="true"
        aria-labelledby="send-changes-title"
        data-testid="send-changes"
        className="fixed left-1/2 top-1/2 z-40 max-h-[90vh] w-[calc(100vw-24px)] max-w-[760px] -translate-x-1/2 -translate-y-1/2 overflow-y-auto rounded-[14px] border border-line bg-raised p-5 md:p-6"
      >
        <div className="flex items-start justify-between gap-3">
          <h2 id="send-changes-title" className="m-0 text-[20px] font-bold">Send changes to {v?.side ?? 'the'}&rsquo;s game</h2>
          <button type="button" onClick={onClose} aria-label="Close" className="rounded-[8px] p-1 text-muted hover:text-fg"><X size={20} aria-hidden /></button>
        </div>
        <p className="mt-1 text-[14px] text-muted">Apps pick these up the next time they check in. One leader sends at a time.</p>

        {q.isError && (
          <Note tone="error" className="mt-4">
            {q.error instanceof ApiError && (q.error.status === 403 || q.error.status === 404)
              ? 'Only the faction leader and co-leaders can see this.'
              : 'The changes could not be loaded. Try again in a moment.'}
          </Note>
        )}
        {!v && !q.isError && <div className="mt-4 h-24" aria-busy="true" data-testid="changes-loading" />}

        {v?.lock && (
          <Note tone="warn" className="mt-4">
            <span data-testid="send-lock">
              {v.lock.mine ? 'Your send is still running or stopped. Finish it first.' : `${v.lock.by} is sending this side right now. Wait until it is done.`}
            </span>
          </Note>
        )}

        {v && !v.hasBaseline && (
          <p className="mt-4 text-[14.5px]" data-testid="no-baseline">{v.side} has not been sent yet. Send the side first. Then this list shows what changed.</p>
        )}
        {v?.hasBaseline && v.changes.length === 0 && (
          <p className="mt-4 text-[14.5px]" data-testid="no-changes">Nothing has changed since the last send.</p>
        )}

        {review.isError && hasMove && (
          <Note tone="info" className="mt-4"><span data-testid="review-failed">Tracking did not answer, so field moves cannot be checked now. The send checks again before it writes.</span></Note>
        )}
        {review.data && !review.data.available && review.data.reason && hasMove && (
          <Note tone="info" className="mt-4"><span data-testid="review-unavailable">{review.data.reason}</span></Note>
        )}

        {v && v.changes.length > 0 && (
          <ul className="m-0 mt-4 list-none space-y-4 p-0" data-testid="change-list">
            {v.changes.map((c: SendChange) => {
              const held = conflicts.get(c.key)
              if (held) {
                // Board G06's amber row: no tick, two buttons. "Field moves win until you choose."
                return (
                  <li key={c.key} className="rounded-[10px] border border-warn-line bg-warn-bg p-3" data-testid="conflict">
                    <div className="flex items-start gap-2 text-[15px] font-semibold">
                      <AlertTriangle size={18} aria-hidden className="mt-0.5 shrink-0 text-warn" /> {held.title}
                    </div>
                    <div className="mt-1 pl-[26px] text-[13.5px] text-muted">{held.detail}</div>
                    <div className="mt-2 flex flex-wrap gap-2 pl-[26px]">
                      {(['tracking', 'planning'] as const).map((side) => (
                        <button
                          key={side}
                          type="button"
                          aria-pressed={choices[c.key] === side}
                          onClick={() => setChoices((x) => ({ ...x, [c.key]: side }))}
                          className={`rounded-[8px] border px-3 py-1.5 text-[14px] font-semibold ${choices[c.key] === side ? 'border-link bg-link text-white' : 'border-line bg-raised text-fg'}`}
                        >
                          {side === 'tracking' ? `Keep Tracking (${short(held.trackingUnit)})` : `Use Planning (${short(held.planningUnit)})`}
                        </button>
                      ))}
                    </div>
                  </li>
                )
              }
              const later = c.sendable && !SENDS_NOW.includes(c.kind)
              return (
                <li key={c.key} className={`flex items-start gap-3 ${c.sendable && !later ? '' : 'opacity-60'}`} data-testid="change">
                  {c.sendable ? (
                    <input
                      type="checkbox"
                      checked={!later && !off.has(c.key)}
                      disabled={later}
                      onChange={() => toggle(c.key)}
                      aria-label={c.title}
                      className="mt-1 h-[18px] w-[18px] shrink-0 accent-[var(--color-link)]"
                    />
                  ) : (
                    <span className="mt-1 h-[18px] w-[18px] shrink-0" aria-hidden />
                  )}
                  <Icon kind={c.kind} />
                  <div className="min-w-0">
                    <div className="text-[15px] font-semibold">{c.title}</div>
                    <div className="text-[13.5px] text-muted">{c.detail}</div>
                    {later && <div className="text-[13px] text-muted" data-testid="later">Sends in a later release.</div>}
                    {c.tag && (
                      <span className="mt-1 inline-block rounded-[4px] border border-ok px-1.5 py-0.5 text-[11px] font-bold uppercase tracking-wide text-ok">{c.tag}</span>
                    )}
                  </div>
                </li>
              )
            })}
          </ul>
        )}

        {v && v.changes.length > 0 && (
          <p className="mt-5 text-[13.5px] text-muted">Only {v.side}&rsquo;s game changes. Unticked changes wait for the next update.</p>
        )}

        {start.isError && (
          <Note tone="error" className="mt-4">{start.error instanceof ApiError ? start.error.message : 'The changes could not be sent. Try again in a moment.'}</Note>
        )}

        <div className="mt-5 flex justify-end gap-3">
          <Button variant="ghost" onClick={onClose}>Cancel</Button>
          <Button
            disabled={ticked === 0 || !!v?.lock || start.isPending}
            onClick={() => start.mutate()}
            data-testid="send-changes-button"
            className="inline-flex items-center gap-2"
          >
            <Send size={16} aria-hidden /> {ticked === 1 ? 'Send 1 change' : `Send ${ticked} changes`}
          </Button>
        </div>
      </div>
    </>
  )
}
