import { useState } from 'react'
import type { SquadCoverageRow } from '@/lib/api'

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
