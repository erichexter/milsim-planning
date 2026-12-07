import { useEffect, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Clock, MapPin, Map as MapIcon, Pencil, Send, Shield, Users, X, BookOpen } from 'lucide-react'
import { Button, Note } from '@/components/ui'
import { ApiError, get, type SendChange, type SendChangesView } from '@/lib/api'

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
 * draws it and works out nothing of its own. The send itself is the next issues (#1065, #1066): until then the
 * button says so and does nothing, because a button that looked live and did nothing would be worse.
 */
export function SendChangesDialog({ planId, onClose }: { planId: string; onClose: () => void }) {
  const q = useQuery({
    queryKey: ['send-changes', planId],
    queryFn: () => get<SendChangesView>(`/plans/${planId}/send/changes`),
    retry: false,
  })
  const [off, setOff] = useState<Set<string>>(new Set())

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])

  const v = q.data
  const ticked = v ? v.changes.filter((c) => c.sendable && !off.has(c.key)).length : 0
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

        {v && v.changes.length > 0 && (
          <ul className="m-0 mt-4 list-none space-y-4 p-0" data-testid="change-list">
            {v.changes.map((c: SendChange) => (
              <li key={c.key} className={`flex items-start gap-3 ${c.sendable ? '' : 'opacity-60'}`} data-testid="change">
                {c.sendable ? (
                  <input
                    type="checkbox"
                    checked={!off.has(c.key)}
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
                  {c.tag && (
                    <span className="mt-1 inline-block rounded-[4px] border border-ok px-1.5 py-0.5 text-[11px] font-bold uppercase tracking-wide text-ok">{c.tag}</span>
                  )}
                </div>
              </li>
            ))}
          </ul>
        )}

        {v && v.changes.length > 0 && (
          <p className="mt-5 text-[13.5px] text-muted">Only {v.side}&rsquo;s game changes. Unticked changes wait for the next update.</p>
        )}

        <div className="mt-5 flex justify-end gap-3">
          <Button variant="ghost" onClick={onClose}>Cancel</Button>
          {/* The send is #1065 and #1066. Until they land the button says so, and sends nothing. */}
          <Button
            disabled
            title="Sending changes opens in a later release"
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
