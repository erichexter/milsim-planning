import { useState } from 'react'
import { useParams } from 'react-router'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Check, ChevronRight, Inbox } from 'lucide-react'
import { Button, Card, Field, Input, Note } from '@/components/ui'
import { useOnline } from '@/hooks/useOnline'
import { ApiError, NetworkError, get, post, type BoardRequest, type ChangeRequestBoard } from '@/lib/api'
import { cn } from '@/lib/utils'

type Tab = 'waiting' | 'approved' | 'denied'
const TABS: { key: Tab; label: string }[] = [
  { key: 'waiting', label: 'Waiting' },
  { key: 'approved', label: 'Approved' },
  { key: 'denied', label: 'Denied' },
]

/** "12 min ago", "3 h ago", "yesterday", "Dec 2". */
function ago(iso: string, now = Date.now()) {
  const mins = Math.max(0, Math.round((now - new Date(iso).getTime()) / 60000))
  if (mins < 60) return `${mins} min ago`
  const hours = Math.round(mins / 60)
  if (hours < 24) return `${hours} h ago`
  if (hours < 48) return 'yesterday'
  const d = new Date(iso)
  return `${['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'][d.getMonth()]} ${d.getDate()}`
}

/**
 * Change requests, board R05 (#1038). The plan sidebar around it is #1009's.
 *
 * Staff decide. A platoon or squad leader sees their own unit's requests here and decides nothing:
 * the API gives them only those, and no decision buttons are drawn.
 */
export function ChangeRequestsPage() {
  const { planId = '' } = useParams()
  const { data, isError } = useQuery({
    queryKey: ['change-requests', planId],
    queryFn: () => get<ChangeRequestBoard>(`/plans/${planId}/change-requests/board`),
    enabled: !!planId,
  })
  const [tab, setTab] = useState<Tab>('waiting')
  const [selected, setSelected] = useState<string | null>(null)

  const frame = (inner: React.ReactNode) => <main className="mx-auto w-full max-w-[1180px] px-4 pb-16 pt-8 md:px-6 md:pt-10">{inner}</main>
  if (isError) return frame(<Note tone="error">Change requests could not be loaded.</Note>)
  if (!data) return frame(<div className="h-40" aria-busy="true" />)

  const list = data[tab]
  const total = data.waiting.length + data.approved.length + data.denied.length
  const current = list.find((r) => r.id === selected) ?? (tab === 'waiting' ? list[0] : undefined)

  return (
    <main data-testid="change-requests" className="mx-auto w-full max-w-[1180px] px-4 pb-16 pt-8 md:px-6 md:pt-10">
      <h1 className="m-0 text-[28px] font-bold">Change requests</h1>
      <p className="mb-0 mt-2 text-[15px] text-muted">
        {data.shortName} players ask to move squad or platoon. The player gets an email when you decide.
      </p>

      {total === 0 ? (
        <Card className="mt-8 max-w-[460px] p-6" data-testid="no-requests">
          <span className="flex h-12 w-12 items-center justify-center rounded-[10px] bg-ink" aria-hidden>
            <Inbox size={18} className="text-muted" />
          </span>
          <h2 className="mb-0 mt-5 text-[17px] font-semibold">No change requests</h2>
          <p className="mb-0 mt-2 text-[14px] text-muted">Players ask from their event page. You get an email for each one.</p>
        </Card>
      ) : (
        <>
          <div role="tablist" className="mt-6 flex gap-6 border-b border-line">
            {TABS.map((t) => (
              <button
                key={t.key}
                role="tab"
                type="button"
                aria-selected={tab === t.key}
                onClick={() => {
                  setTab(t.key)
                  setSelected(null)
                }}
                className={cn('-mb-px flex items-center gap-2 border-b-2 pb-3 text-[15px]', tab === t.key ? 'border-link font-semibold text-fg' : 'border-transparent text-muted')}
              >
                {t.label}
                <span className="rounded-full bg-raised px-2 text-[12px] text-muted">{data[t.key].length}</span>
              </button>
            ))}
          </div>

          <div className="mt-6 grid gap-4 lg:grid-cols-2">
            <ul className="m-0 flex list-none flex-col gap-3 p-0" data-testid="request-cards">
              {list.length === 0 && <li className="text-[14px] text-muted">Nothing here.</li>}
              {list.map((r) => (
                <li key={r.id}>
                  <button
                    type="button"
                    onClick={() => setSelected(r.id)}
                    aria-pressed={current?.id === r.id}
                    className={cn('w-full rounded-[12px] border bg-panel p-4 text-left', current?.id === r.id ? 'border-2 border-link p-[15px]' : 'border-line hover:bg-raised')}
                  >
                    <div className="flex items-baseline justify-between gap-3">
                      <span>
                        <span className="font-mono text-[14px] font-bold">{r.player.callsign ?? r.player.name}</span>
                        {r.player.callsign && <span className="ml-3 text-[14px] text-muted">{r.player.name}</span>}
                      </span>
                      <span className="shrink-0 text-[13px] text-muted">{ago(r.createdAt)}</span>
                    </div>
                    <div className="mt-1 text-[13.5px] text-muted">
                      Now: {r.player.now}
                      {r.target && ` · asks for ${r.target}`}
                    </div>
                    <div className="mt-2 text-[14.5px]">“{r.note}”</div>
                    {r.commanderNote && <div className="mt-2 text-[13.5px] text-muted">Your note: {r.commanderNote}</div>}
                  </button>
                </li>
              ))}
            </ul>

            {tab === 'waiting' && current && (data.canDecide ? <Decide key={current.id} planId={planId} board={data} r={current} /> : (
              <Note tone="info">The faction leader and co-leaders decide. You see the requests from your own unit.</Note>
            ))}
          </div>
        </>
      )}
    </main>
  )
}

function Decide({ planId, board, r }: { planId: string; board: ChangeRequestBoard; r: BoardRequest }) {
  const qc = useQueryClient()
  const online = useOnline()
  const name = r.player.callsign ?? r.player.name
  const [to, setTo] = useState(r.targetSquadId ?? board.squads.find((s) => s.platoonId === r.targetPlatoonId)?.id ?? '')
  const [note, setNote] = useState('')
  const [notify, setNotify] = useState(true)
  const [denying, setDenying] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const squad = board.squads.find((s) => s.id === to)
  const mates = squad ? r.teamMatesBySquad[squad.id] ?? 0 : 0

  async function decide(path: string, body: object) {
    setBusy(true)
    setError(null)
    try {
      await post(`/plans/${planId}/change-requests/${r.id}/${path}`, body)
      await qc.invalidateQueries({ queryKey: ['change-requests', planId] })
    } catch (err) {
      setError(err instanceof ApiError || err instanceof NetworkError ? err.message : 'It was not saved.')
      setBusy(false)
    }
  }

  return (
    <Card className="p-6" data-testid="decide">
      <h2 className="m-0 text-[19px] font-semibold">Move {name}</h2>
      <p className="mb-0 mt-1 text-[14px] text-muted">{[r.player.name, r.player.team && `Team ${r.player.team}`].filter(Boolean).join(' · ')}</p>

      <div className="mt-5 grid grid-cols-[1fr_auto_1fr] items-end gap-3">
        <div>
          <div className="text-[13px] text-muted">From</div>
          <div className="mt-1 text-[15px] font-semibold">{r.player.now}</div>
        </div>
        <ChevronRight size={18} aria-hidden className="mb-2 text-muted" />
        <Field label="To" htmlFor="move-to">
          <select id="move-to" value={to} onChange={(e) => setTo(e.target.value)} className="h-10 w-full rounded-[8px] border border-control bg-ink px-3 text-[15px] text-fg">
            <option value="" disabled>
              Choose a squad
            </option>
            {board.squads.map((s) => (
              <option key={s.id} value={s.id}>
                {s.platoonName} › {s.name} ({s.players})
              </option>
            ))}
          </select>
        </Field>
      </div>
      {squad && r.player.team && mates > 0 && (
        <div className="mt-4 flex items-center gap-2 rounded-[10px] border border-ok bg-ok-bg px-3.5 py-2.5 text-[13.5px]" data-testid="team-hint">
          <Check size={16} aria-hidden className="text-ok" /> {mates} of the {squad.players} players in {squad.name} are on team {r.player.team}.
        </div>
      )}

      <div className="mt-5">
        <Field label={denying ? 'Reason the player sees' : 'Note to the player (optional)'} htmlFor="decision-note">
          <Input id="decision-note" value={note} maxLength={1000} onChange={(e) => setNote(e.target.value)} />
        </Field>
      </div>
      <label className="mt-4 flex items-center gap-2 text-[14.5px]">
        <input type="checkbox" checked={notify} onChange={(e) => setNotify(e.target.checked)} /> Email {name}
      </label>
      {error && <Note tone="error" className="mt-4">{error}</Note>}

      <div className="mt-5 flex flex-wrap gap-3">
        {denying ? (
          <>
            <Button type="button" variant="danger" disabled={busy || !online || !note.trim()} onClick={() => decide('deny', { commanderNote: note, notify })}>
              Deny request
            </Button>
            <Button type="button" variant="ghost" onClick={() => setDenying(false)}>
              Back
            </Button>
          </>
        ) : (
          <>
            <Button type="button" disabled={busy || !online || !squad} onClick={() => decide('approve', { platoonId: squad!.platoonId, squadId: squad!.id, commanderNote: note || null, notify })}>
              Approve and move
            </Button>
            <Button type="button" variant="danger" onClick={() => setDenying(true)}>
              Deny…
            </Button>
          </>
        )}
      </div>
      <p className="mb-0 mt-3 text-[13px] text-muted">Deny asks for a reason the player sees.</p>
    </Card>
  )
}
