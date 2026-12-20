import { useEffect, useMemo, useState } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { Button, Field, Input, Note } from '@/components/ui'
import { useDraft } from '@/hooks/useUnsavedChanges'
import {
  EMPTY_DRAFT, EVENT_NAME_MAX, FIELD_MAX, PLAN_DRAFT_KEY,
  type DraftErrors, type PlanDraft, validateDraft,
} from '@/lib/planDraft'
import { ZONE_CHOICES, guessZone, zoneLabel } from '@/lib/timezone'
import { cn } from '@/lib/utils'
import { get, type FieldView } from '@/lib/api'
import { CopyFromPastPlan } from '@/components/CopyFromPastPlan'
import { COPY_DRAFT_KEY, describeCopy, readCopyChoice, type CopyChoice } from '@/lib/copyChoice'

const STEPS = ['Event', 'Your side', 'Your people'] as const

/**
 * C01, "Plan my side" step 1 of 3 (#993).
 *
 * Step 1 does NOT create the plan. The API needs a side name and that is step 2's question
 * (#994), so the answers here are kept as a draft and step 2 sends both.
 */
export function PlanStepEventPage() {
  const navigate = useNavigate()
  const [saved, saveDraft] = useDraft(PLAN_DRAFT_KEY)

  const [draft, setDraft] = useState<PlanDraft>(() => {
    if (!saved) return EMPTY_DRAFT
    try {
      return { ...EMPTY_DRAFT, ...(JSON.parse(saved) as Partial<PlanDraft>) }
    } catch {
      return EMPTY_DRAFT
    }
  })
  const [shown, setShown] = useState<DraftErrors>({})
  const [zoneOpen, setZoneOpen] = useState(false)
  const [savedCopy, saveCopy] = useDraft(COPY_DRAFT_KEY)
  const [copy, setCopy] = useState<CopyChoice | null>(() => readCopyChoice(savedCopy))
  const [copyOpen, setCopyOpen] = useState(false)
  const keepCopy = (c: CopyChoice | null) => {
    setCopy(c)
    saveCopy(c ? JSON.stringify(c) : null)
    setCopyOpen(false)
  }

  const errors = useMemo(() => validateDraft(draft), [draft])

  /* The zone follows the field until the leader overrules it. The board draws it as a sentence
   * with a Change link, not as a picker, because it is right nearly always and asking every time
   * would be a question with one answer. */
  const guess = useMemo(() => guessZone(draft.fieldName), [draft.fieldName])
  const zoneId = draft.timeZone || guess.id

  useEffect(() => {
    saveDraft(JSON.stringify(draft))
  }, [draft, saveDraft])

  /* "New event at this field" on K00 (#1087) opens this step with ?field=<id>. A draft for another
   * field, or for none, is a different event, so it starts fresh with the field's name. The plan
   * gets the field's map when step 2 makes it. */
  const [params] = useSearchParams()
  const fieldParam = params.get('field')
  useEffect(() => {
    if (!fieldParam || draft.fieldId === fieldParam) return
    let live = true
    get<FieldView>(`/fields/${fieldParam}`)
      .then((f) => {
        if (live) setDraft({ ...EMPTY_DRAFT, fieldId: f.id, fieldName: f.location ? `${f.name}, ${f.location}` : f.name })
      })
      .catch(() => { /* Not on its staff, or gone: carry on as a plain plan. */ })
    return () => { live = false }
  }, [fieldParam, draft.fieldId])

  const set = <K extends keyof PlanDraft>(key: K, value: PlanDraft[K]) =>
    setDraft((d) => ({ ...d, [key]: value }))

  function next() {
    if (Object.keys(errors).length > 0) {
      setShown(errors)
      return
    }
    saveDraft(JSON.stringify({ ...draft, timeZone: zoneId }))
    navigate('/plans/new/side')
  }

  const err = (k: keyof PlanDraft) => shown[k] ?? null

  return (
    <main data-testid="plan-step-event" className="mx-auto w-full max-w-[880px] px-4 pb-32 pt-8 md:px-6 md:pt-10">
      <p className="m-0 text-[13px] text-muted">Plan my side · takes about 2 minutes</p>
      <h1 className="mt-1 text-[28px] font-bold leading-tight tracking-tight">
        Which event is your side playing?
      </h1>

      {/* The way in to path B for a person with no field yet. The account menu shows "Your fields" only to field
        * staff (M3 review M3), so this is where a first field starts. */}
      <p data-testid="run-a-field" className="mb-0 mt-2 text-[14px] text-muted">
        Run a small field? <Link to="/fields" className="font-semibold text-link">Start with your field</Link>
      </p>

      <Stepper current={0} />

      <div className="mt-7 flex flex-col gap-5">
        <Field label="Event name" required htmlFor="eventName" error={err('eventName')}
               hint="As the event calls it. Your players see this name.">
          <Input
            id="eventName" value={draft.eventName} maxLength={EVENT_NAME_MAX + 1}
            invalid={!!err('eventName')} onChange={(e) => set('eventName', e.target.value)}
            placeholder="OP: KESTREL RIDGE"
          />
        </Field>

        <div className="grid gap-4 md:grid-cols-3">
          <Field label="Game starts" required htmlFor="startsOn" error={err('startsOn')}>
            <div className="flex gap-2">
              <Input id="startsOn" type="date" value={draft.startsOn} invalid={!!err('startsOn')}
                     onChange={(e) => set('startsOn', e.target.value)} />
              <Input aria-label="Start time" type="time" value={draft.startsAtTime}
                     onChange={(e) => set('startsAtTime', e.target.value)} />
            </div>
          </Field>

          <Field label="Ends" htmlFor="endsOn" error={err('endsOn') ?? err('endsAtTime')}>
            <div className="flex gap-2">
              <Input id="endsOn" type="date" value={draft.endsOn} invalid={!!err('endsOn')}
                     onChange={(e) => set('endsOn', e.target.value)} />
              <Input aria-label="End time" type="time" value={draft.endsAtTime}
                     invalid={!!err('endsAtTime')} onChange={(e) => set('endsAtTime', e.target.value)} />
            </div>
          </Field>

          <Field label="Gate opens (optional)" htmlFor="gate">
            <Input id="gate" type="time" value={draft.gateOpensAtTime}
                   onChange={(e) => set('gateOpensAtTime', e.target.value)} />
          </Field>
        </div>

        <p data-testid="zone-line" className="-mt-2 m-0 text-[13px] text-muted">
          Time zone: <strong className="font-semibold text-fg">{zoneLabel(zoneId)}</strong>
          {guess.fromField && !draft.timeZone ? ', from the field. ' : '. '}
          <button type="button" onClick={() => setZoneOpen((v) => !v)} className="font-semibold text-link">
            Change
          </button>
        </p>

        {zoneOpen && (
          <Field label="Time zone" htmlFor="zone">
            <select
              id="zone" value={zoneId} onChange={(e) => { set('timeZone', e.target.value); setZoneOpen(false) }}
              className="w-full rounded-note border border-line bg-raised px-3 py-2 text-[14.5px]"
            >
              {ZONE_CHOICES.map((z) => (
                <option key={z.id} value={z.id}>{z.label}</option>
              ))}
            </select>
          </Field>
        )}

        <Field label="Field" required htmlFor="fieldName" error={err('fieldName')}
               hint="Centers your map. You draw the AO later, from the event's field map if it has one.">
          <Input
            id="fieldName" value={draft.fieldName} maxLength={FIELD_MAX + 1}
            invalid={!!err('fieldName')} onChange={(e) => set('fieldName', e.target.value)}
            placeholder="Kestrel Ranch, Dripping Springs, TX"
          />
        </Field>

        <Field label="Event website or ticket page" htmlFor="eventSiteUrl" error={err('eventSiteUrl')}
               hint="Optional. Shown to your players so they buy tickets from the event.">
          <Input
            id="eventSiteUrl" value={draft.eventSiteUrl} invalid={!!err('eventSiteUrl')}
            onChange={(e) => set('eventSiteUrl', e.target.value)}
            placeholder="kestrelranch.example/kestrel-ridge"
          />
        </Field>

        <Note tone="info">
          Your plan is private to you and your co-leaders. The event and OPFOR never need BLUFOR,
          and nothing is sent to them.
        </Note>

        {/* C06 (#1039). It chooses here and copies when step 2 makes the plan. */}
        {copy ? (
          <Note tone="info">
            Copying from {copy.label}: {describeCopy(copy)}. It is copied when you create the plan.{' '}
            <button type="button" className="font-semibold text-link" onClick={() => setCopyOpen(true)}>Change</button>
            {' · '}
            <button type="button" className="font-semibold text-link" onClick={() => keepCopy(null)}>Do not copy</button>
          </Note>
        ) : (
          <div>
            <button type="button" className="text-[15px] font-semibold text-link hover:underline" onClick={() => setCopyOpen(true)}>
              Copy from a past plan
            </button>
          </div>
        )}
        {copyOpen && <CopyFromPastPlan eventName={draft.eventName} value={copy} onSave={keepCopy} onClose={() => setCopyOpen(false)} />}
      </div>

      <div className="fixed inset-x-0 bottom-0 border-t border-line bg-bg/95 backdrop-blur">
        <div className="mx-auto flex w-full max-w-[880px] items-center justify-between gap-3 px-4 py-4 md:px-6">
          <Button variant="ghost" onClick={() => navigate('/plans')}>Cancel</Button>
          <Button onClick={next}>Next: your side</Button>
        </div>
      </div>
    </main>
  )
}

function Stepper({ current }: { current: number }) {
  return (
    <ol className="mt-6 flex items-center gap-3" data-testid="stepper">
      {STEPS.map((label, i) => (
        <li key={label} className="flex min-w-0 flex-1 items-center gap-3">
          <span
            aria-current={i === current ? 'step' : undefined}
            className={cn(
              'grid h-7 w-7 shrink-0 place-items-center rounded-full text-[13px] font-bold',
              i === current ? 'bg-button text-white' : 'bg-raised text-muted',
            )}
          >
            {i + 1}
          </span>
          <span className={cn('truncate text-[14px]', i === current ? 'font-semibold' : 'text-muted')}>
            {label}
          </span>
          {i < STEPS.length - 1 && <span className="hidden h-px flex-1 bg-line sm:block" aria-hidden />}
        </li>
      ))}
    </ol>
  )
}
