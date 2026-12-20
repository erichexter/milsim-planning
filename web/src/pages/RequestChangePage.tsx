import { useState, type FormEvent } from 'react'
import { useParams } from 'react-router'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Button, Card, Chip, Field, Note } from '@/components/ui'
import { useOnline } from '@/hooks/useOnline'
import { ApiError, NetworkError, api, get, post, type ChangeKind, type MyAssignment, type MyChangeRequest, type UnitsTree } from '@/lib/api'

const KINDS: { key: ChangeKind; label: string }[] = [
  { key: 'squad', label: 'Move to another squad' },
  { key: 'platoon', label: 'Move to another platoon' },
  { key: 'other', label: 'Something else' },
]

/**
 * "Ask to change squad", the player's side (#1038; P08 draws it on a phone). The player home that
 * links here is #1037's; until it lands this is reachable on its own at /plans/:planId/request-change.
 *
 * Asking changes nothing: the squad stays the same until a leader decides, and the page says so.
 */
export function RequestChangePage() {
  const { planId = '' } = useParams()
  const qc = useQueryClient()
  const online = useOnline()
  const me = useQuery({ queryKey: ['my-assignment', planId], queryFn: () => get<MyAssignment>(`/plans/${planId}/my-assignment`), enabled: !!planId })
  const units = useQuery({ queryKey: ['units', planId], queryFn: () => get<UnitsTree>(`/plans/${planId}/units`), enabled: !!planId })
  const mine = useQuery({
    queryKey: ['change-request', planId, 'mine'],
    // 204 when there is none, which the client reads as undefined.
    queryFn: async () => (await api<MyChangeRequest | undefined>(`/plans/${planId}/change-requests/mine`)) ?? null,
    enabled: !!planId,
  })

  const [kind, setKind] = useState<ChangeKind>('squad')
  const [target, setTarget] = useState('')
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const frame = (inner: React.ReactNode) => <main className="mx-auto w-full max-w-[560px] px-4 pb-16 pt-6">{inner}</main>
  if (me.isError) return frame(<Note tone="error">Your assignment could not be loaded.</Note>)
  if (!me.data || !units.data || mine.isPending) return frame(<div className="h-40" aria-busy="true" />)

  const a = me.data
  const squads = units.data.platoons.flatMap((p) => p.squads.map((s) => ({ ...s, platoon: p.name }))).filter((s) => s.id !== a.squad?.id)
  const platoons = units.data.platoons.filter((p) => p.id !== a.platoon?.id)
  const pending = mine.data?.status === 'Pending' ? mine.data : null

  async function send(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await post(`/plans/${planId}/change-requests`, {
        note,
        kind,
        targetSquadId: kind === 'squad' && target ? target : null,
        targetPlatoonId: kind === 'platoon' && target ? target : null,
      })
      setNote('')
      await qc.invalidateQueries({ queryKey: ['change-request', planId, 'mine'] })
    } catch (err) {
      setError(err instanceof ApiError || err instanceof NetworkError ? err.message : 'The request was not sent.')
    } finally {
      setBusy(false)
    }
  }

  async function cancel() {
    if (!pending) return
    setBusy(true)
    try {
      await api(`/plans/${planId}/change-requests/${pending.id}`, { method: 'DELETE' })
      await qc.invalidateQueries({ queryKey: ['change-request', planId, 'mine'] })
    } catch (err) {
      setError(err instanceof ApiError || err instanceof NetworkError ? err.message : 'The request was not cancelled.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <main data-testid="request-change" className="mx-auto w-full max-w-[560px] px-4 pb-16 pt-6">
      <h1 className="m-0 text-[24px] font-bold">Request a change</h1>

      <Card className="mt-4 px-4 py-3">
        <div className="text-[11.5px] font-bold uppercase tracking-wide text-muted">You are in</div>
        <div className="mt-1 text-[15px] font-semibold" data-testid="you-are-in">
          {a.isAssigned ? [a.platoon?.name, a.squad?.name].filter(Boolean).join(' › ') : 'Not in a squad yet'}
        </div>
      </Card>

      {pending ? (
        <Card className="mt-6 border-warn-line p-4" data-testid="pending-request">
          <Chip tone="amber">Waiting</Chip>
          <div className="mt-2 text-[15px]">
            {pending.target ? `Move to ${pending.target}` : pending.kind === 'platoon' ? 'Move to another platoon' : pending.kind === 'squad' ? 'Move to another squad' : 'Something else'}
          </div>
          <div className="mt-1 text-[14px] text-muted">“{pending.note}”</div>
          <button type="button" className="mt-2 text-[14px] text-err hover:underline" onClick={cancel} disabled={busy}>
            Cancel request
          </button>
        </Card>
      ) : (
        <form onSubmit={send} className="mt-6 flex flex-col gap-5">
          <fieldset className="m-0 flex flex-col gap-3 border-0 p-0">
            <legend className="mb-2 text-[14px] text-muted">What do you want?</legend>
            {KINDS.map((k) => (
              <label key={k.key} className="flex items-center gap-3 text-[15.5px]">
                <input
                  type="radio"
                  name="kind"
                  value={k.key}
                  checked={kind === k.key}
                  onChange={() => {
                    setKind(k.key)
                    setTarget('')
                  }}
                />
                {k.label}
              </label>
            ))}
          </fieldset>

          {kind !== 'other' && (
            <Field label={kind === 'squad' ? 'Which squad? (optional)' : 'Which platoon? (optional)'} htmlFor="target">
              <select id="target" value={target} onChange={(e) => setTarget(e.target.value)} className="h-11 w-full rounded-control border border-control bg-ink px-3 text-[15px] text-fg">
                <option value="">Any</option>
                {kind === 'squad'
                  ? squads.map((s) => (
                      <option key={s.id} value={s.id}>
                        {s.name} ({s.players.length})
                      </option>
                    ))
                  : platoons.map((p) => (
                      <option key={p.id} value={p.id}>
                        {p.name}
                      </option>
                    ))}
              </select>
            </Field>
          )}

          <Field label="Why" htmlFor="why" hint="The leaders decide. You get an email either way; your squad stays the same until then.">
            <textarea
              id="why"
              value={note}
              maxLength={1000}
              rows={4}
              onChange={(e) => setNote(e.target.value)}
              className="w-full rounded-control border border-control bg-ink px-3 py-2.5 text-[15px] text-fg outline-none focus:border-2 focus:border-link focus:px-[11px]"
            />
          </Field>
          {error && <Note tone="error">{error}</Note>}
          <Button type="submit" block disabled={busy || !online || !note.trim()}>
            {busy ? 'Sending…' : 'Send request'}
          </Button>
          <p className="m-0 text-[13px] text-muted">If it is approved after the side is in Tracking, your squad there changes when the leaders send the update.</p>
        </form>
      )}
      {mine.data && mine.data.status !== 'Pending' && (
        <Note tone="info" className="mt-6">
          Your last request was {mine.data.status === 'Approved' ? 'approved' : 'denied'}.{mine.data.commanderNote ? ` “${mine.data.commanderNote}”` : ''}
        </Note>
      )}
    </main>
  )
}
