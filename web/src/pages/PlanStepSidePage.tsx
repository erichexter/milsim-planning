import { useEffect, useMemo, useState } from 'react'
import { useNavigate } from 'react-router'
import { useMutation } from '@tanstack/react-query'
import { Check } from 'lucide-react'
import { Button, Card, Chip, Field, Input, Note } from '@/components/ui'
import { COPY_DRAFT_KEY, readCopyChoice } from '@/lib/copyChoice'
import { useDraft } from '@/hooks/useUnsavedChanges'
import { ApiError, post } from '@/lib/api'
import {
  EMPTY_DRAFT, EMPTY_SIDE, PLAN_DRAFT_KEY, SHORT_NAME_MAX, SIDE_DRAFT_KEY, SIDE_NAME_MAX,
  apiTime, normalizeSiteUrl, splitEmails, validateSide,
  type PlanDraft, type SideDraft, type SideErrors,
} from '@/lib/planDraft'
import { cn } from '@/lib/utils'

/** The swatches C02 offers. A free-form color picker is a decision nobody needs to make. */
const SIDE_COLORS = ['#2EC4B6', '#3B82F6', '#22C55E', '#A855F7', '#64748B'] as const
const OPFOR_COLORS = ['#E0A040', '#EF4444', '#F97316', '#EAB308', '#78716C'] as const

/**
 * C02, "Plan my side" step 2 of 3 (#994).
 *
 * This is where the plan is actually made. Step 1 could not: the API needs a side name, and that
 * is this screen's first question.
 */
export function PlanStepSidePage() {
  const navigate = useNavigate()
  const [savedEvent] = useDraft(PLAN_DRAFT_KEY)
  const [savedSide, saveSide] = useDraft(SIDE_DRAFT_KEY)
  const [savedCopy, saveCopy] = useDraft(COPY_DRAFT_KEY)
  const [madeId, setMadeId] = useState<string | null>(null)

  const event: PlanDraft = useMemo(() => {
    if (!savedEvent) return EMPTY_DRAFT
    try {
      return { ...EMPTY_DRAFT, ...(JSON.parse(savedEvent) as Partial<PlanDraft>) }
    } catch {
      return EMPTY_DRAFT
    }
  }, [savedEvent])

  const [side, setSide] = useState<SideDraft>(() => {
    if (!savedSide) return EMPTY_SIDE
    try {
      return { ...EMPTY_SIDE, ...(JSON.parse(savedSide) as Partial<SideDraft>) }
    } catch {
      return EMPTY_SIDE
    }
  })
  const [shown, setShown] = useState<SideErrors>({})
  const [failed, setFailed] = useState<string | null>(null)

  const errors = useMemo(() => validateSide(side), [side])

  useEffect(() => {
    saveSide(JSON.stringify(side))
  }, [side, saveSide])

  const set = <K extends keyof SideDraft>(key: K, value: SideDraft[K]) =>
    setSide((d) => ({ ...d, [key]: value }))

  const create = useMutation({
    mutationFn: () =>
      post<{ id: string }>('/plans', {
        eventName: event.eventName,
        startsOn: event.startsOn || null,
        endsOn: event.endsOn || null,
        startsAtTime: apiTime(event.startsAtTime),
        endsAtTime: apiTime(event.endsAtTime),
        gateOpensAtTime: apiTime(event.gateOpensAtTime),
        timeZone: event.timeZone || null,
        fieldName: event.fieldName || null,
        fieldId: event.fieldId ?? null,
        eventSiteUrl: normalizeSiteUrl(event.eventSiteUrl),
        sideName: side.sideName.trim(),
        shortName: side.shortName.trim() || null,
        sideColor: side.sideColor,
        cap: side.cap.trim() ? Number(side.cap) : null,
        opforName: side.opforName.trim() || 'OPFOR',
        opforColor: side.opforColor,
        opforSize: side.opforSize.trim() ? Number(side.opforSize) : null,
        /* Only sent when the box is ticked. Unticking must not quietly keep an address the leader
         * decided against. */
        opforLeaderEmail: side.inviteOpforLeader ? side.opforLeaderEmail.trim() || null : null,
        coLeaderEmails: splitEmails(side.coLeaderEmails),
      }),
    onSuccess: async (made) => {
      saveSide(null)
      setMadeId(made.id)
      /* C06 (#1039): the plan exists now, so the copy chosen in step 1 runs. If it fails the plan
       * is still made, and the page says so rather than moving on as if it had worked. */
      const copy = readCopyChoice(savedCopy)
      if (copy) {
        try {
          await post(`/plans/${made.id}/copy-from`, { sourcePlanId: copy.sourcePlanId, units: copy.units, briefing: copy.briefing, radioNets: copy.radioNets })
          saveCopy(null)
        } catch (e) {
          setFailed(`Your plan is made, but the copy from ${copy.label} did not work: ${e instanceof ApiError ? e.message : 'try again later'}`)
          return
        }
      }
      /* STEP 3 NEEDS THE PLAN. It previews an import against this side's roster, so it is
       * reached by id. /plans/new/people carried nothing and could only have guessed which
       * plan had just been made. */
      navigate(`/plans/${made.id}/people`)
    },
    onError: (e: Error) => setFailed(e instanceof ApiError ? e.message : 'That did not save. Try again.'),
  })

  /* STEP 1 FIRST. Landing here with no event draft means a bookmark or a reload after the draft
   * was cleared, and the plan cannot be made without it. */
  if (!event.eventName) {
    return (
      <main className="mx-auto w-full max-w-[880px] px-4 pb-16 pt-10 md:px-6">
        <Note tone="info">
          Start with the event first.{' '}
          <button type="button" className="font-semibold text-link" onClick={() => navigate('/plans/new')}>
            Go to step 1
          </button>
        </Note>
      </main>
    )
  }

  function next() {
    if (Object.keys(errors).length > 0) {
      setShown(errors)
      return
    }
    setFailed(null)
    create.mutate()
  }

  const err = (k: keyof SideDraft) => shown[k] ?? null

  return (
    <main data-testid="plan-step-side" className="mx-auto w-full max-w-[880px] px-4 pb-32 pt-8 md:px-6 md:pt-10">
      <p className="m-0 text-[13px] text-muted">
        Plan my side · {event.eventName} <span className="text-muted">(draft saved)</span>
      </p>
      <h1 className="mt-1 text-[28px] font-bold leading-tight tracking-tight">Your side (BLUFOR)</h1>

      <Stepper />

      <Card className="mt-7 flex flex-col gap-5 border-l-4 p-5" style={{ borderLeftColor: side.sideColor }}>
        <div className="grid gap-4 md:grid-cols-[1fr_auto_auto_auto]">
          <Field label="Side name" required htmlFor="sideName" error={err('sideName')}>
            <Input id="sideName" value={side.sideName} maxLength={SIDE_NAME_MAX + 1}
                   invalid={!!err('sideName')} onChange={(e) => set('sideName', e.target.value)}
                   placeholder="Task Force Raven" />
          </Field>
          <Field label="Short name" htmlFor="shortName" error={err('shortName')}>
            <Input id="shortName" value={side.shortName} maxLength={SHORT_NAME_MAX + 1}
                   invalid={!!err('shortName')} onChange={(e) => set('shortName', e.target.value)}
                   placeholder="Raven" className="md:w-[140px]" />
          </Field>
          <Swatches label="Color" name="sideColor" value={side.sideColor}
                    choices={SIDE_COLORS} onPick={(c) => set('sideColor', c)} />
          <Field label="Cap" htmlFor="cap" error={err('cap')} hint="Optional">
            <Input id="cap" inputMode="numeric" value={side.cap} invalid={!!err('cap')}
                   onChange={(e) => set('cap', e.target.value)} placeholder="200" className="md:w-[110px]" />
          </Field>
        </div>

        <Field label="Co-leaders (optional), by email" htmlFor="coLeaders" error={err('coLeaderEmails')}
               hint={`Add now or later in Faction settings. You can run ${side.shortName.trim() || 'your side'} alone.`}>
          <Input id="coLeaders" value={side.coLeaderEmails} invalid={!!err('coLeaderEmails')}
                 onChange={(e) => set('coLeaderEmails', e.target.value)} placeholder="jo.park@example.com" />
        </Field>
      </Card>

      <Card className="mt-4 flex flex-col gap-5 p-5" data-testid="opfor-card">
        <div>
          <div className="flex items-center gap-2">
            <h2 className="m-0 text-[15px] font-bold tracking-wide">OPFOR</h2>
            <Chip tone="neutral">Optional</Chip>
          </div>
          <p className="mt-1 m-0 text-[13px] text-muted">
            The side you play against. Just a name for your briefing and map; OPFOR never sees your plan.
          </p>
        </div>

        <div className="grid gap-4 md:grid-cols-[1fr_auto_auto]">
          <Field label="Name" htmlFor="opforName">
            <Input id="opforName" value={side.opforName} maxLength={121}
                   onChange={(e) => set('opforName', e.target.value)} placeholder="OPFOR" />
          </Field>
          <Swatches label="Color" name="opforColor" value={side.opforColor}
                    choices={OPFOR_COLORS} onPick={(c) => set('opforColor', c)} />
          <Field label="About how many" htmlFor="opforSize" error={err('opforSize')}
                 hint="For your briefing only">
            <Input id="opforSize" inputMode="numeric" value={side.opforSize} invalid={!!err('opforSize')}
                   onChange={(e) => set('opforSize', e.target.value)} placeholder="200"
                   className="md:w-[150px]" />
          </Field>
        </div>

        <div className="flex flex-wrap items-start justify-between gap-3">
          <label className="flex cursor-pointer items-start gap-2.5">
            <input
              type="checkbox" checked={side.inviteOpforLeader}
              onChange={(e) => set('inviteOpforLeader', e.target.checked)}
              className="mt-0.5 h-[18px] w-[18px] shrink-0 accent-button"
            />
            <span className="text-[14px]">
              Invite the OPFOR leader to plan with BLUFOR too (plans stay private)
            </span>
          </label>
          {!side.inviteOpforLeader && (
            <span className="text-[13px] text-muted">Ticking shows an email field.</span>
          )}
        </div>

        {side.inviteOpforLeader && (
          <Field label="Their leader's email" htmlFor="opforLeaderEmail"
                 hint="Optional. They get their own plan, never yours.">
            <Input id="opforLeaderEmail" value={side.opforLeaderEmail}
                   onChange={(e) => set('opforLeaderEmail', e.target.value)}
                   placeholder="their.leader@example.com" />
          </Field>
        )}
      </Card>

      {failed && (
        <Note tone="error" className="mt-4">
          {failed}
          {madeId && (
            <>
              {' '}
              <button type="button" className="font-semibold text-link" onClick={() => navigate('/plans/new/people')}>
                Go on without it
              </button>
            </>
          )}
        </Note>
      )}

      <div className="fixed inset-x-0 bottom-0 border-t border-line bg-bg/95 backdrop-blur">
        <div className="mx-auto flex w-full max-w-[880px] items-center justify-between gap-3 px-4 py-4 md:px-6">
          <Button variant="ghost" onClick={() => navigate('/plans/new')}>Back</Button>
          <Button onClick={next} disabled={create.isPending}>Next: your people</Button>
        </div>
      </div>
    </main>
  )
}

function Swatches({
  label, name, value, choices, onPick,
}: {
  label: string
  name: string
  value: string
  choices: readonly string[]
  onPick: (c: string) => void
}) {
  return (
    <fieldset className="flex flex-col gap-1.5 border-0 p-0">
      <legend className="text-[13px] font-medium text-fg/90">{label}</legend>
      <div className="flex items-center gap-1.5">
        {choices.map((c) => (
          <label key={c} className="cursor-pointer">
            <input type="radio" name={name} value={c} checked={value === c}
                   onChange={() => onPick(c)} className="sr-only peer" />
            <span
              aria-hidden
              style={{ backgroundColor: c }}
              className={cn(
                'block h-7 w-7 rounded-[7px] ring-offset-2 ring-offset-panel peer-focus-visible:ring-2',
                value === c ? 'ring-2 ring-fg' : 'ring-1 ring-line',
              )}
            />
            <span className="sr-only">{c}</span>
          </label>
        ))}
      </div>
    </fieldset>
  )
}

function Stepper() {
  return (
    <ol className="mt-6 flex items-center gap-3" data-testid="stepper">
      <li className="flex min-w-0 flex-1 items-center gap-3">
        <span className="grid h-7 w-7 shrink-0 place-items-center rounded-full bg-ok text-bg">
          <Check size={16} aria-hidden />
          <span className="sr-only">Event, done</span>
        </span>
        <span className="truncate text-[14px] text-muted">Event</span>
        <span className="hidden h-px flex-1 bg-ok sm:block" aria-hidden />
      </li>
      <li className="flex min-w-0 flex-1 items-center gap-3">
        <span aria-current="step"
              className="grid h-7 w-7 shrink-0 place-items-center rounded-full bg-button text-white text-[13px] font-bold">
          2
        </span>
        <span className="truncate text-[14px] font-semibold">Your side</span>
        <span className="hidden h-px flex-1 bg-line sm:block" aria-hidden />
      </li>
      <li className="flex min-w-0 items-center gap-3">
        <span className="grid h-7 w-7 shrink-0 place-items-center rounded-full bg-raised text-muted text-[13px] font-bold">
          3
        </span>
        <span className="truncate text-[14px] text-muted">Your people</span>
      </li>
    </ol>
  )
}
