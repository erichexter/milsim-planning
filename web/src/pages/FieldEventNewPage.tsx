import { useState, type ReactNode } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { Check } from 'lucide-react'
import { buttonClass } from '@/components/buttonStyle'
import { Button, Chip, Field, Input, Note } from '@/components/ui'
import { ApiError, NetworkError, get, post, type FieldEventMade, type FieldEventSource, type FieldView } from '@/lib/api'
import { keptRows, nextName, sameWeekdayNextYear, sourceLabel } from '@/lib/fieldEvents'
import { guessZone, zoneLabel } from '@/lib/timezone'
import { cn } from '@/lib/utils'

type Start = 'copy' | 'template'

/**
 * "New event at this field", K01 (#1088, path B). Copy last year's event is the main start: the
 * field's map and rules come from the field page, and the sides, the one-page briefing and the
 * sign-up questions come from last year. The template is the start for a field's first year.
 *
 * NOTHING IS EMAILED HERE. The tick box is a choice for when sign-up is published; the copy itself
 * sends nothing, and the note under it says so in the board's words.
 */
export function FieldEventNewPage() {
  const { fieldId = '' } = useParams()
  const navigate = useNavigate()
  const field = useQuery({ queryKey: ['field', fieldId], queryFn: () => get<FieldView>(`/fields/${fieldId}`) })
  const sources = useQuery({ queryKey: ['field', fieldId, 'sources'], queryFn: () => get<FieldEventSource[]>(`/fields/${fieldId}/events/sources`) })

  /* Null means "not touched": the value then follows the chosen past event. The newest past event
   * is chosen first, with its weekday a year on and its hours. With no past event here, the
   * template is the only start. Derived, not copied into state by an effect, so a refetch of the
   * list cannot overwrite what the organizer typed. */
  const [picked, setStart] = useState<Start | null>(null)
  const [sourceId, setSourceId] = useState<string | null>(null)
  const [typedDate, setDate] = useState<string | null>(null)
  const [typedFrom, setFrom] = useState<string | null>(null)
  const [typedTo, setTo] = useState<string | null>(null)
  const [email, setEmail] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const list = sources.data ?? []
  const source = list.find((s) => s.id === sourceId) ?? list[0] ?? null
  const start: Start = picked ?? (source ? 'copy' : 'template')
  const fromSource = start === 'copy' && source !== null
  const date = typedDate ?? (fromSource ? sameWeekdayNextYear(source.startsOn) : '')
  const from = typedFrom ?? (fromSource && source.startsAtTime ? source.startsAtTime.slice(0, 5) : '10:00')
  const to = typedTo ?? (fromSource && source.endsAtTime ? source.endsAtTime.slice(0, 5) : '15:00')

  function pick(s: FieldEventSource) {
    setSourceId(s.id)
    setDate(null)
    setFrom(null)
    setTo(null)
  }

  if (field.isPending || sources.isPending) return <main className="mx-auto w-full max-w-[880px] px-4 pt-10 text-muted md:px-6">Loading the field…</main>
  if (field.isError || sources.isError) {
    const err = field.error ?? sources.error
    const gone = err instanceof ApiError && (err.status === 404 || err.status === 403)
    return (
      <main className="mx-auto w-full max-w-[880px] px-4 pt-10 md:px-6">
        <Note tone="error">{gone ? 'This field does not exist, or you are not on its staff.' : 'The field did not load. Try again.'}</Note>
      </main>
    )
  }
  const f = field.data
  const copying = start === 'copy' && source !== null
  const zone = copying && source.timeZone ? source.timeZone : guessZone(f.location ?? f.name).id
  const year = date ? date.slice(0, 4) : ''
  /* "Winter Op 2026" becomes "Winter Op 2027", following the chosen date. The server does the same
   * when no name is sent; sending it keeps the button and the new plan in step. */
  const name = copying
    ? nextName(source.name, source.startsOn.slice(0, 4), year)
    : `${f.name} ${year}`.trim()

  async function create() {
    setError(null)
    if (!date) { setError('Choose the new date.'); return }
    if (from && to && to <= from) { setError('The event must end after it starts.'); return }
    setBusy(true)
    try {
      const made = await post<FieldEventMade>(`/fields/${fieldId}/events`, {
        copyFrom: copying ? source.id : null,
        startsOn: date,
        startsAtTime: from || null,
        endsAtTime: to || null,
        timeZone: zone,
        emailPastPlayers: copying && email,
        name,
      })
      /* Straight to K02, the event page: the two sides are one event (#1089). */
      navigate(`/fields/${fieldId}/events/${made.id}`)
    } catch (err) {
      setError(err instanceof ApiError || err instanceof NetworkError ? err.message : 'The event was not created. Try again.')
      setBusy(false)
    }
  }

  const when = (
    <div className="grid gap-4 sm:grid-cols-2">
      <Field label="New date" htmlFor="newDate" required>
        <Input id="newDate" className="min-w-0" type="date" value={date} onChange={(e) => setDate(e.target.value)} />
      </Field>
      <Field label="Hours" htmlFor="hoursFrom">
        <div className="flex flex-wrap items-center gap-2">
          <Input id="hoursFrom" className="w-[132px] min-w-0" aria-label="Starts at" type="time" value={from} onChange={(e) => setFrom(e.target.value)} />
          <span aria-hidden>–</span>
          <Input aria-label="Ends at" className="w-[132px] min-w-0" type="time" value={to} onChange={(e) => setTo(e.target.value)} />
          <span className="shrink-0 text-[14px] text-muted">{zoneLabel(zone)}</span>
        </div>
      </Field>
    </div>
  )

  return (
    <main data-testid="field-event-new" className="mx-auto w-full max-w-[880px] px-4 pb-32 pt-8 md:px-6 md:pt-12">
      <h1 className="m-0 text-[28px] font-bold">New event at {f.name}</h1>

      <div className="mt-6 space-y-4">
        <Choice
          checked={start === 'copy'} disabled={list.length === 0} onPick={() => setStart('copy')} testId="start-copy"
          title={<>Copy last year's event <Chip tone="green" className="ml-3">Fastest</Chip></>}
          sub={list.length === 0 ? 'No past event here yet. Start from the template; next year you can copy it.' : undefined}
        >
          {start === 'copy' && source && (
            <div className="mt-4 space-y-5">
              <select
                aria-label="Last year's event" value={source.id}
                onChange={(e) => { const s = list.find((x) => x.id === e.target.value); if (s) pick(s) }}
                className="h-11 w-full max-w-[560px] rounded-control border border-control bg-ink px-3 text-[15px] text-fg"
              >
                {list.map((s) => <option key={s.id} value={s.id}>{sourceLabel(s)}</option>)}
              </select>
              {when}
              <div>
                <h2 className="m-0 mb-2 text-[15px] font-semibold">Kept</h2>
                <ul className="m-0 list-none space-y-2 p-0" data-testid="kept">
                  {keptRows(source, f).map((r) => (
                    <li key={r.label} className="grid grid-cols-[20px_1fr] gap-x-2 text-[15px] sm:grid-cols-[20px_176px_1fr]">
                      <Check size={18} className="mt-0.5 text-ok" aria-hidden />
                      <span className="font-semibold">{r.label}</span>
                      <span className="col-start-2 text-[14px] text-muted sm:col-start-3">{r.detail}</span>
                    </li>
                  ))}
                </ul>
              </div>
              <label className="flex cursor-pointer items-start gap-2.5">
                <input type="checkbox" checked={email} onChange={(e) => setEmail(e.target.checked)} className="mt-0.5 h-[18px] w-[18px] shrink-0 accent-button" />
                <span className="text-[15px]">Email last year's {source.players} {source.players === 1 ? 'player' : 'players'} when you publish sign-up</span>
              </label>
              <p className="m-0 text-[14px] text-muted">
                Nothing is emailed until you publish. Players are never copied.
              </p>
            </div>
          )}
        </Choice>

        <Choice
          checked={start === 'template'} onPick={() => setStart('template')} testId="start-template"
          title="Start from the template"
          sub={`Two sides, 5 hours, a one-page briefing, ${f.name}'s map and rules.`}
        >
          {start === 'template' && <div className="mt-4">{when}</div>}
        </Choice>
      </div>

      {error && <Note tone="error" className="mt-4">{error}</Note>}

      <div className="fixed inset-x-0 bottom-0 border-t border-line bg-bg/95 backdrop-blur">
        <div className="mx-auto flex w-full max-w-[880px] items-center justify-between gap-3 px-4 py-4 md:px-6">
          <Link to={`/fields/${fieldId}`} className={buttonClass('ghost')}>Cancel</Link>
          <Button onClick={create} disabled={busy}>{busy ? 'Creating…' : `Create ${name}`}</Button>
        </div>
      </div>
    </main>
  )
}

/** One start, as a radio card. The chosen card has the blue border K01 draws. */
function Choice({ checked, disabled, onPick, title, sub, children, testId }: {
  checked: boolean; disabled?: boolean; onPick: () => void; title: ReactNode; sub?: string; children?: ReactNode; testId: string
}) {
  return (
    <section data-testid={testId} className={cn('rounded-card border bg-raised p-5', checked ? 'border-button border-2' : 'border-line', disabled && 'opacity-70')}>
      <label className={cn('flex items-start gap-3', disabled ? 'cursor-default' : 'cursor-pointer')}>
        <input type="radio" name="start" checked={checked} disabled={disabled} onChange={onPick} className="mt-1 h-5 w-5 shrink-0 accent-[var(--color-link)]" />
        <span>
          <span className="flex items-center text-[17px] font-semibold">{title}</span>
          {sub && <span className="mt-1 block text-[14px] text-muted">{sub}</span>}
        </span>
      </label>
      {children && <div className="sm:pl-8">{children}</div>}
    </section>
  )
}
