import { useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { ApiError, api, type SquadCoverageRow } from '@/lib/api'

/**
 * "Mark a tracker" for one squad (#1207), shared by G05 and G03 (#1219) so the two screens cannot drift.
 * It offers the squad's people who are not leaders and not yet marked; leaders already count. The
 * pages decide who sees it: both are staff pages, and the server refuses anyone else (404).
 */
export function MarkTracker({ q, busy, onMark }: { q: SquadCoverageRow; busy: boolean; onMark: (id: string, isTracker: boolean) => void }) {
  const [pick, setPick] = useState('')
  const marked = q.members.filter((m) => m.isTracker && !m.isLeader)
  const candidates = q.members.filter((m) => !m.isTracker && !m.isLeader)
  return (
    <>
      {!q.covered && candidates.length > 0 && (
        <>
          <select aria-label={`Mark a tracker in ${q.squad}`} value={pick} onChange={(e) => setPick(e.target.value)} className="rounded-[8px] border border-line bg-bg px-2 py-1.5 text-[13px]">
            <option value="">Mark a tracker…</option>
            {candidates.map((m) => <option key={m.playerId} value={m.playerId}>{m.name}</option>)}
          </select>
          <button disabled={!pick || busy} onClick={() => { onMark(pick, true); setPick('') }} className="rounded-[8px] border border-line bg-transparent px-3 py-1.5 text-[13px]">Mark</button>
        </>
      )}
      {marked.length > 0 && (
        <p className="m-0 mt-1 w-full text-[12.5px] text-muted">
          Marked: {marked.map((m) => m.name).join(', ')}{' '}
          {marked.map((m) => <button key={m.playerId} disabled={busy} aria-label={`Clear the mark on ${m.name}`} onClick={() => onMark(m.playerId, false)} className="ml-1 bg-transparent p-0 text-link underline">Clear {m.name}</button>)}
        </p>
      )}
    </>
  )
}

/**
 * After the send, marking a tracker only changes a flag: the person already got the event mail that says the
 * app is optional (M1c review M8). This offers to mail them the app links now. It is the same call as
 * "Resend our email to one player", and the server picks the app mail because the person is now a tracker.
 * Before the send there is no offer: the send itself mails them.
 */
export function MailOffer({ planId, offer, onDone }: { planId: string; offer: { id: string; name: string } | null; onDone: () => void }) {
  const [result, setResult] = useState<{ ok: boolean; text: string } | null>(null)
  const mail = useMutation({
    mutationFn: (id: string) => api(`/plans/${planId}/send/emails/${id}/resend`, { method: 'POST' }),
    onSuccess: () => setResult({ ok: true, text: 'The app email went out.' }),
    onError: (e) => setResult({ ok: false, text: e instanceof ApiError ? e.message : 'The email did not go out. Try again in a minute.' }),
  })
  if (!offer) return null
  return (
    <div className="mt-2 flex flex-wrap items-center gap-2 text-[13.5px]" data-testid="mail-offer">
      {result ? (
        <p role={result.ok ? 'status' : 'alert'} className={`m-0 ${result.ok ? 'text-ok' : 'text-err'}`}>{result.text}</p>
      ) : (
        <>
          <span>Marked {offer.name}. They got the event email, which says the app is optional. Mail them the app links now?</span>
          <button disabled={mail.isPending} onClick={() => mail.mutate(offer.id)} className="rounded-[8px] border border-line bg-transparent px-3 py-1.5 text-[13px]">Mail {offer.name} the app links</button>
        </>
      )}
      <button onClick={() => { setResult(null); onDone() }} className="bg-transparent p-0 text-link underline">{result ? 'Close' : 'Not now'}</button>
    </div>
  )
}

/** The name to show in the offer: the member of any squad with this id. */
export function memberName(squads: SquadCoverageRow[], id: string): string {
  return squads.flatMap((q) => q.members).find((m) => m.playerId === id)?.name ?? 'this player'
}
