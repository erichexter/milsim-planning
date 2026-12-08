import { useState, type FormEvent, type ReactNode } from 'react'
import { Link, useParams } from 'react-router'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Plus } from 'lucide-react'
import { AoPreview } from '@/components/AoPreview'
import { buttonClass } from '@/components/buttonStyle'
import { Button, Card, Field, Input, Note } from '@/components/ui'
import { ApiError, NetworkError, del, get, post, put, type FieldView } from '@/lib/api'
import { eventLine, waiverLabel } from '@/lib/fieldEvents'
import { safeHref } from '@/lib/safeHref'
import { initials } from '@/lib/utils'

function errorText(err: unknown, fallback: string) {
  return err instanceof ApiError || err instanceof NetworkError ? err.message : fallback
}

const linkButton = 'border-0 bg-transparent p-0 text-[15px] font-semibold text-link hover:underline cursor-pointer'

/**
 * The field page, K00 (#1087, path B). What a small field keeps from one annual event to the next:
 * its map, its rules, the waiver link, its staff and a transferable owner, and the events held there.
 *
 * The waiver is a link and nothing more. BLUFOR records no acceptance; the field signs players in at
 * its own gate (README Q22).
 */
export function FieldPage() {
  const { fieldId = '' } = useParams()
  const key = ['field', fieldId]
  const qc = useQueryClient()
  const q = useQuery({ queryKey: key, queryFn: () => get<FieldView>(`/fields/${fieldId}`) })
  const keep = (v: FieldView) => qc.setQueryData(key, v)

  if (q.isPending) return <main className="mx-auto w-full max-w-[1152px] px-4 pt-10 text-muted md:px-6">Loading the field…</main>
  if (q.isError) {
    const gone = q.error instanceof ApiError && (q.error.status === 404 || q.error.status === 403)
    return (
      <main className="mx-auto w-full max-w-[1152px] px-4 pt-10 md:px-6">
        <Note tone="error">{gone ? 'This field does not exist, or you are not on its staff.' : errorText(q.error, 'The field did not load. Try again.')}</Note>
      </main>
    )
  }
  const f = q.data

  return (
    <main data-testid="field-page" className="mx-auto w-full max-w-[1152px] px-4 pb-16 pt-8 md:px-6 md:pt-10">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="m-0 text-[30px] font-bold">{f.name}</h1>
          <p className="mb-0 mt-1 text-[15px] text-muted">
            {[f.location, f.role === 'owner' ? 'your field' : 'you are on the staff'].filter(Boolean).join(' · ')}
          </p>
        </div>
        <Link to={`/fields/${f.id}/new-event`} className={buttonClass('primary')}>
          <Plus size={18} aria-hidden /> New event at this field
        </Link>
      </div>

      <div className="mt-6 grid gap-6 md:grid-cols-2">
        <MapCard field={f} onSaved={keep} />
        <RulesCard field={f} onSaved={keep} />
        <StaffCard field={f} onSaved={keep} onChanged={() => qc.invalidateQueries({ queryKey: key })} />
        <EventsCard field={f} />
      </div>
    </main>
  )
}

function Panel({ title, action, children, testId }: { title: string; action?: ReactNode; children: ReactNode; testId: string }) {
  return (
    <Card className="p-5" data-testid={testId}>
      <div className="mb-4 flex items-center justify-between gap-3">
        <h2 className="m-0 text-[18px] font-bold">{title}</h2>
        {action}
      </div>
      {children}
    </Card>
  )
}

function MapCard({ field, onSaved }: { field: FieldView; onSaved: (v: FieldView) => void }) {
  const [editing, setEditing] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const mine = field.events.filter((e) => e.canOpen)

  async function keepMap(planId: string) {
    setError(null)
    try {
      onSaved(await put<FieldView>(`/fields/${field.id}/map`, { planId }))
      setEditing(false)
    } catch (err) {
      setError(errorText(err, 'The map did not save. Try again.'))
    }
  }

  return (
    <Panel title="Field map" testId="field-map" action={<button type="button" className={linkButton} onClick={() => setEditing((x) => !x)}>{editing ? 'Done' : 'Edit'}</button>}>
      {field.map ? (
        <>
          <AoPreview ring={field.map.boundary.coordinates[0] ?? null} width={508} height={180} testId="field-ao" />
          <p className="mb-0 mt-3 text-[14px] text-muted">AO, {field.map.points} points, {field.map.basemap} · reused by every event here</p>
        </>
      ) : (
        <p className="m-0 text-[15px] text-muted">No map yet. Draw the AO in an event's map editor, then keep it here.</p>
      )}
      {editing && (
        <div className="mt-4 border-t border-line pt-4">
          {mine.length === 0 ? (
            <p className="m-0 text-[14px] text-muted">Start an event here and draw its AO first. Then keep that AO as the field map.</p>
          ) : (
            <ul className="m-0 list-none space-y-2 p-0">
              {mine.map((e) => (
                <li key={e.planId} className="flex items-center justify-between gap-3">
                  <span className="text-[15px]">{e.eventName}</span>
                  <Button variant="ghost" onClick={() => keepMap(e.planId)}>Use this event's map</Button>
                </li>
              ))}
            </ul>
          )}
          {error && <Note tone="error" className="mt-3">{error}</Note>}
        </div>
      )}
    </Panel>
  )
}

function RulesCard({ field, onSaved }: { field: FieldView; onSaved: (v: FieldView) => void }) {
  const [editing, setEditing] = useState(false)
  const [fps, setFps] = useState(field.fpsLimits ?? '')
  const [eyes, setEyes] = useState(field.eyeProtection ?? '')
  const [waiver, setWaiver] = useState(field.waiverUrl ? waiverLabel(field.waiverUrl) : '')
  const [error, setError] = useState<string | null>(null)

  async function save(e: FormEvent) {
    e.preventDefault()
    setError(null)
    try {
      onSaved(await put<FieldView>(`/fields/${field.id}`, {
        name: field.name, location: field.location, fpsLimits: fps, eyeProtection: eyes, waiverUrl: waiver,
      }))
      setEditing(false)
    } catch (err) {
      setError(errorText(err, 'The rules did not save. Try again.'))
    }
  }

  const waiverHref = field.waiverUrl ? safeHref(field.waiverUrl) : null

  return (
    <Panel title="Rules and waiver" testId="field-rules" action={!editing && <button type="button" className={linkButton} onClick={() => setEditing(true)}>Edit</button>}>
      {editing ? (
        <form onSubmit={save} className="space-y-4">
          <Field label="FPS limits" htmlFor="fps"><Input id="fps" value={fps} maxLength={300} onChange={(e) => setFps(e.target.value)} /></Field>
          <Field label="Eye protection" htmlFor="eyes"><Input id="eyes" value={eyes} maxLength={300} onChange={(e) => setEyes(e.target.value)} /></Field>
          <Field label="Waiver" htmlFor="waiver" hint="A link to your own waiver. Players sign it at your gate; BLUFOR records nothing.">
            <Input id="waiver" value={waiver} maxLength={500} placeholder="cedarhill.example/waiver" onChange={(e) => setWaiver(e.target.value)} />
          </Field>
          {error && <Note tone="error">{error}</Note>}
          <div className="flex gap-2">
            <Button type="submit">Save</Button>
            <Button type="button" variant="ghost" onClick={() => setEditing(false)}>Cancel</Button>
          </div>
        </form>
      ) : (
        <dl className="m-0 space-y-4">
          <Rule label="FPS limits">{field.fpsLimits ?? 'Not set'}</Rule>
          <Rule label="Eye protection">{field.eyeProtection ?? 'Not set'}</Rule>
          <Rule label="Waiver">
            {field.waiverUrl ? (
              <>
                {waiverHref ? <a href={waiverHref} target="_blank" rel="noreferrer" className="text-fg">{waiverLabel(field.waiverUrl)}</a> : waiverLabel(field.waiverUrl)}
                {' '}(a link; signed at the gate)
              </>
            ) : 'Not set'}
          </Rule>
        </dl>
      )}
    </Panel>
  )
}

function Rule({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div>
      <dt className="text-[13px] text-muted">{label}</dt>
      <dd className="m-0 mt-1 text-[15px]">{children}</dd>
    </div>
  )
}

function StaffCard({ field, onSaved, onChanged }: { field: FieldView; onSaved: (v: FieldView) => void; onChanged: () => void }) {
  const owner = field.role === 'owner'
  const [adding, setAdding] = useState(false)
  const [email, setEmail] = useState('')
  const [transferring, setTransferring] = useState(false)
  const [to, setTo] = useState('')
  const [error, setError] = useState<string | null>(null)
  const others = field.staff.filter((s) => s.role !== 'owner')

  async function add(e: FormEvent) {
    e.preventDefault()
    setError(null)
    try {
      onSaved(await post<FieldView>(`/fields/${field.id}/staff`, { email: email.trim() }))
      setEmail('')
      setAdding(false)
    } catch (err) {
      setError(errorText(err, 'That person was not added. Try again.'))
    }
  }

  async function transfer(e: FormEvent) {
    e.preventDefault()
    setError(null)
    try {
      await post(`/fields/${field.id}/staff/${to}/ownership`)
      setTransferring(false)
      onChanged()
    } catch (err) {
      setError(errorText(err, 'The field was not handed over. Try again.'))
    }
  }

  async function remove(accountId: string) {
    setError(null)
    try {
      await del(`/fields/${field.id}/staff/${accountId}`)
      onChanged()
    } catch (err) {
      setError(errorText(err, 'That person was not removed. Try again.'))
    }
  }

  return (
    <Panel title="Field staff" testId="field-staff" action={owner && !adding && <button type="button" className={linkButton} onClick={() => setAdding(true)}>Add</button>}>
      <ul className="m-0 list-none space-y-4 p-0">
        {field.staff.map((s) => (
          <li key={s.accountId} className="flex items-center gap-3">
            <span className="flex h-8 w-8 shrink-0 items-center justify-center rounded-full bg-avatar-bg text-[12px] font-bold text-lime" aria-hidden>
              {initials(s.name, s.name)}
            </span>
            <div className="min-w-0 flex-1">
              <div className="text-[15px] font-semibold">{s.name}</div>
              <div className="text-[13px] text-muted">{s.role === 'owner' ? 'Owner' : 'Staff · can run events'}</div>
            </div>
            {owner && s.role !== 'owner' && (
              <button type="button" className={linkButton + ' text-[13px] text-muted'} onClick={() => remove(s.accountId)} aria-label={`Remove ${s.name}`}>Remove</button>
            )}
          </li>
        ))}
      </ul>

      {adding && (
        <form onSubmit={add} className="mt-4 space-y-3 border-t border-line pt-4">
          <Field label="Their email" htmlFor="staff-email" hint="They need a BLUFOR account. Staff can run events here.">
            <Input id="staff-email" type="email" value={email} onChange={(e) => setEmail(e.target.value)} />
          </Field>
          <div className="flex gap-2">
            <Button type="submit" disabled={!email.trim()}>Add to staff</Button>
            <Button type="button" variant="ghost" onClick={() => setAdding(false)}>Cancel</Button>
          </div>
        </form>
      )}

      {owner && (
        transferring ? (
          <form onSubmit={transfer} className="mt-4 space-y-3 border-t border-line pt-4" data-testid="transfer-form">
            {others.length === 0 ? (
              <p className="m-0 text-[14px] text-muted">Add the new owner to the staff first.</p>
            ) : (
              <Field label="New owner" htmlFor="new-owner" hint="You stay on the staff. Only the owner adds staff and hands the field on.">
                <select id="new-owner" value={to} onChange={(e) => setTo(e.target.value)} className="h-11 w-full rounded-control border border-control bg-ink px-3 text-[15px] text-fg">
                  <option value="">Choose a staff member</option>
                  {others.map((s) => <option key={s.accountId} value={s.accountId}>{s.name}</option>)}
                </select>
              </Field>
            )}
            <div className="flex gap-2">
              {others.length > 0 && <Button type="submit" disabled={!to}>Hand over the field</Button>}
              <Button type="button" variant="ghost" onClick={() => setTransferring(false)}>Cancel</Button>
            </div>
          </form>
        ) : (
          <button type="button" className={linkButton + ' mt-6 block'} onClick={() => setTransferring(true)}>Transfer ownership</button>
        )
      )}
      {error && <Note tone="error" className="mt-3">{error}</Note>}
    </Panel>
  )
}

function EventsCard({ field }: { field: FieldView }) {
  return (
    <Panel title="Events" testId="field-events">
      {field.events.length === 0 ? (
        <p className="m-0 text-[15px] text-muted">No events here yet.</p>
      ) : (
        <ul className="m-0 list-none space-y-4 p-0">
          {field.events.map((e) => (
            <li key={e.planId}>
              <div className="text-[15px] font-semibold">
                {e.canOpen ? <Link to={e.eventId ? `/fields/${field.id}/events/${e.eventId}` : `/plans/${e.planId}`} className="text-fg no-underline hover:underline">{e.eventName}</Link> : e.eventName}
              </div>
              <div className="text-[13px] text-muted">{eventLine(e)}</div>
            </li>
          ))}
        </ul>
      )}
    </Panel>
  )
}
