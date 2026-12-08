import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { X } from 'lucide-react'
import { Button, Field, Note } from '@/components/ui'
import { get, type CopySource } from '@/lib/api'
import { formatDates } from '@/lib/utils'
import type { CopyChoice } from '@/lib/copyChoice'

const sourceLabel = (s: CopySource) =>
  `${s.shortName} · ${s.eventName} · ${formatDates(s.startsOn, s.endsOn)} · ${s.players} ${s.players === 1 ? 'player' : 'players'}`

/**
 * "Copy from a past plan", board C06 (#1039). It chooses; it copies nothing itself. The copy runs
 * when step 2 makes the plan, because until then there is no plan to copy into.
 *
 * Players and change requests are never offered: each is a person who said yes to one event.
 */
export function CopyFromPastPlan({ eventName, value, onSave, onClose }: {
  eventName: string
  value: CopyChoice | null
  onSave: (c: CopyChoice) => void
  onClose: () => void
}) {
  const sources = useQuery({ queryKey: ['copy-sources'], queryFn: () => get<CopySource[]>('/plans/copy-sources') })
  const [picked, setSourceId] = useState(value?.sourcePlanId ?? '')
  // The newest plan is the usual starting point, so it is chosen until the leader picks another.
  const sourceId = picked || sources.data?.[0]?.id || ''
  const [units, setUnits] = useState(value?.units ?? true)
  const [briefing, setBriefing] = useState(value?.briefing ?? true)
  const [radioNets, setRadioNets] = useState(value?.radioNets ?? true)

  const src = sources.data?.find((s) => s.id === sourceId)
  const short = src?.shortName ?? 'your'

  const rows: { label: string; detail: string; on: boolean; set: (v: boolean) => void }[] = src
    ? [
        { label: 'Platoons and squads (empty)', detail: `${src.platoons} platoons, ${src.squads} squads, names only`, on: units, set: setUnits },
        { label: 'Briefing: SOP, comms, what to bring', detail: `${src.sections} sections, the text only`, on: briefing, set: setBriefing },
        { label: 'Radio nets', detail: `${src.nets} nets; checked for conflicts again`, on: radioNets, set: setRadioNets },
      ]
    : []

  return (
    <div className="fixed inset-0 z-50 flex items-start justify-center overflow-y-auto bg-black/60 px-4 py-10">
      <div role="dialog" aria-modal="true" aria-labelledby="c06-title" className="w-full max-w-[640px] rounded-dialog border border-line bg-panel p-6" data-testid="copy-dialog">
        <div className="flex items-start justify-between gap-4">
          <h2 id="c06-title" className="m-0 text-[22px] font-bold">Copy from a past plan</h2>
          <button type="button" onClick={onClose} aria-label="Close" className="text-muted hover:text-fg">
            <X size={20} />
          </button>
        </div>
        <p className="mb-0 mt-2 text-[15px] text-muted">
          Start {src ? `${short}'s` : 'your'} plan for {eventName || 'this event'} from a plan you led before.
        </p>

        {sources.isError && <Note tone="error" className="mt-4">Your past plans could not be loaded.</Note>}
        {sources.data && sources.data.length === 0 && (
          <Note tone="info" className="mt-4">You have not led a plan before, so there is nothing to copy yet.</Note>
        )}

        {src && (
          <>
            <div className="mt-5">
              <Field label="Copy from" htmlFor="copy-from">
                <select id="copy-from" value={sourceId} onChange={(e) => setSourceId(e.target.value)} className="h-10 w-full rounded-control border border-control bg-ink px-3 text-[15px] text-fg">
                  {sources.data!.map((s) => (
                    <option key={s.id} value={s.id}>
                      {sourceLabel(s)}
                    </option>
                  ))}
                </select>
              </Field>
              <p className="mb-0 mt-3 text-[13.5px] text-muted">Name, dates and field come from step 1.</p>
            </div>

            <fieldset className="m-0 mt-6 border-0 p-0">
              <legend className="mb-3 text-[15px] font-semibold">What to copy</legend>
              <div className="flex flex-col gap-3" data-testid="copy-parts">
                {rows.map((r) => (
                  <label key={r.label} className="grid gap-1 text-[15px] md:grid-cols-[1fr_1fr] md:gap-4">
                    <span className="flex items-center gap-3">
                      <input type="checkbox" checked={r.on} onChange={(e) => r.set(e.target.checked)} />
                      {r.label}
                    </span>
                    <span className="pl-7 text-[13.5px] text-muted md:pl-0">{r.detail}</span>
                  </label>
                ))}
              </div>
            </fieldset>

            <Note tone="info" className="mt-6">
              Players and change requests are not copied. Ask last time's {short} players again from Recruiting.
            </Note>
          </>
        )}

        <div className="mt-6 flex flex-wrap justify-end gap-3">
          <Button type="button" variant="ghost" onClick={onClose}>
            Cancel
          </Button>
          <Button
            type="button"
            disabled={!src || !(units || briefing || radioNets)}
            onClick={() => src && onSave({ sourcePlanId: src.id, label: `${src.shortName} · ${src.eventName}`, shortName: src.shortName, units, briefing, radioNets })}
          >
            Copy into {short}'s plan
          </Button>
        </div>
      </div>
    </div>
  )
}
