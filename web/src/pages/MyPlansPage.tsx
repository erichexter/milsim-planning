import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { AlertTriangle, Plus, RotateCw } from 'lucide-react'
import { Invitations } from '@/components/Invitations'
import { Button, Card, Chip, Note } from '@/components/ui'
import { useAccount } from '@/hooks/useAccount'
import { ApiError, get, type MyPlans, type PlanRole, type PlanSummary } from '@/lib/api'
import { cn, formatDates } from '@/lib/utils'

const ROLE_LABEL: Record<PlanRole, string> = {
  owner: 'Faction leader',
  coLeader: 'Co-leader',
  platoonLeader: 'Platoon leader',
  squadLeader: 'Squad leader',
  player: 'Player',
}

const STATUS: Record<PlanSummary['status'], { label: string; tone: 'neutral' | 'blue' | 'green' | 'amber' }> = {
  Draft: { label: 'Draft', tone: 'amber' },
  Recruiting: { label: 'Recruiting', tone: 'blue' },
  InTracking: { label: 'In Tracking', tone: 'green' },
  Ended: { label: 'Ended', tone: 'neutral' },
}

function isPast(p: PlanSummary, today: string) {
  const last = p.endsOn ?? p.startsOn
  return !!last && last < today
}

function PlanCard({ plan }: { plan: PlanSummary }) {
  const status = STATUS[plan.status]
  return (
    <li>
      <Card className="flex items-center gap-4 p-4 md:p-5">
        <span className="h-14 w-1.5 shrink-0 rounded-full" style={{ backgroundColor: plan.sideColor }} aria-hidden />
        <div className="min-w-0 flex-1">
          <div className="truncate text-[17px] font-semibold">{plan.sideName}</div>
          <div className="truncate text-[14px] text-muted">
            {plan.eventName} · {formatDates(plan.startsOn, plan.endsOn)}
            {plan.fieldName ? ` · ${plan.fieldName}` : ''}
          </div>
        </div>
        <div className="hidden flex-col items-end gap-1.5 sm:flex">
          <Chip tone={status.tone}>{status.label}</Chip>
          <span className="text-[13px] text-muted">{ROLE_LABEL[plan.myRole]}</span>
        </div>
      </Card>
    </li>
  )
}

function Group({ title, plans }: { title: string; plans: PlanSummary[] }) {
  if (plans.length === 0) return null
  return (
    <section className="mt-8 first:mt-6">
      <h2 className="mb-3 text-[12px] font-bold uppercase tracking-wider text-muted">{title}</h2>
      <ul className="m-0 flex list-none flex-col gap-3 p-0">
        {plans.map((p) => (
          <PlanCard key={p.id} plan={p} />
        ))}
      </ul>
    </section>
  )
}

/** O04: three skeleton cards, and a hint once it takes long. */
function Loading() {
  const [slow, setSlow] = useState(false)
  useEffect(() => {
    const t = setTimeout(() => setSlow(true), 3000)
    return () => clearTimeout(t)
  }, [])
  return (
    <div aria-busy="true" aria-label="Loading your plans" className="mt-6 flex flex-col gap-3">
      {[0, 1, 2].map((i) => (
        <Card key={i} className="flex items-center gap-5 p-5">
          <div className="skeleton h-20 w-16 shrink-0 rounded-[10px]" />
          <div className="flex flex-1 flex-col gap-3">
            <div className="skeleton h-4 w-[30%] max-w-64" />
            <div className="skeleton h-3 w-[50%] max-w-[420px]" />
            <div className="skeleton h-3 w-[25%] max-w-56" />
          </div>
          <div className="skeleton hidden h-2.5 w-48 md:block" />
          <div className="skeleton hidden h-10 w-24 rounded-[10px] md:block" />
        </Card>
      ))}
      <p className="mt-4 text-[14px] text-muted" role="status">
        {slow ? 'Still loading... If this takes more than 10 seconds, try again.' : 'Loading your plans…'}
      </p>
    </div>
  )
}

/** O05: the plans did not load. Says that nothing changed, offers a retry, and shows the error id. */
export function LoadError({ error, onRetry, what = 'Your plans did not load' }: { error: unknown; onRetry: () => void; what?: string }) {
  const errorId = error instanceof ApiError ? error.errorId : null
  return (
    <Card className="mt-6 border-err-line-dim p-6 md:p-8">
      <div className="flex gap-5">
        <span className="flex h-12 w-12 shrink-0 items-center justify-center rounded-[10px] bg-err-bg text-err" aria-hidden>
          <AlertTriangle size={20} />
        </span>
        <div className="min-w-0">
          <h2 className="m-0 text-[19px] font-bold">{what}</h2>
          <p className="mb-0 mt-1.5 text-[15px] text-muted">
            BLUFOR did not answer. Your plans are safe; nothing was changed. Try again in a moment.
          </p>
          <Button className="mt-6" onClick={onRetry}>
            <RotateCw size={16} aria-hidden /> Try again
          </Button>
          {errorId && (
            <p className="mb-0 mt-4 font-mono text-[12.5px] text-muted">Error id {errorId} · tell support this id if it keeps happening.</p>
          )}
        </div>
      </div>
    </Card>
  )
}

/** My plans (O01 in M1). M0 draws its loading (O04) and error (O05) states and a plain list. */
export function MyPlansPage() {
  const [tab, setTab] = useState<'upcoming' | 'past'>('upcoming')
  const account = useAccount()
  const plans = useQuery({ queryKey: ['plans'], queryFn: () => get<MyPlans>('plans'), retry: 1 })
  const today = new Date().toISOString().slice(0, 10)

  const pick = (list: PlanSummary[]) => list.filter((p) => (tab === 'past' ? isPast(p, today) : !isPast(p, today)))
  const data = plans.data
  const empty = data && pick(data.lead).length + pick(data.helpPlan).length + pick(data.playIn).length === 0

  return (
    <main className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-8 md:px-6 md:pt-10">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <h1 className="m-0 text-[30px] font-bold">My plans</h1>
        <Button disabled title="Plan my side opens in the next release" aria-describedby="plan-side-later">
          <Plus size={18} aria-hidden /> Plan my side for an event
        </Button>
      </div>
      <p id="plan-side-later" className="sr-only">
        Plan my side opens in the next release.
      </p>

      {account.data && !account.data.emailConfirmed && (
        <Note tone="info" className="mt-5">
          Confirm your email to take your place on a side. <Link to="/confirm-email?next=/plans">Confirm it now</Link>
        </Note>
      )}

      <div role="tablist" aria-label="When" className="mt-6 flex gap-7 border-b border-line">
        {(['upcoming', 'past'] as const).map((t) => (
          <button
            key={t}
            role="tab"
            aria-selected={tab === t}
            onClick={() => setTab(t)}
            className={cn(
              'relative -mb-px pb-3 text-[15.5px]',
              tab === t ? 'font-semibold text-fg after:absolute after:inset-x-0 after:bottom-0 after:h-[3px] after:rounded-full after:bg-button' : 'text-muted hover:text-fg',
            )}
          >
            {t === 'upcoming' ? 'Upcoming' : 'Past'}
          </button>
        ))}
      </div>

      {/*
        Invitations sit above the lists and draw nothing when there are none, so the page is unchanged
        for almost everybody. Above, because an unanswered invitation is the one thing on this page that
        is waiting on the person rather than the other way round (M0 review M2).
      */}
      <Invitations />

      {plans.isPending && <Loading />}
      {plans.isError && <LoadError error={plans.error} onRetry={() => plans.refetch()} />}
      {data && !empty && (
        <>
          <Group title="Sides I lead" plans={pick(data.lead)} />
          <Group title="Sides I help plan" plans={pick(data.helpPlan)} />
          <Group title="I play in" plans={pick(data.playIn)} />
        </>
      )}
      {data && empty && (
        <Card className="mt-6 p-8 text-center">
          <h2 className="m-0 text-[19px] font-bold">{tab === 'past' ? 'No past plans' : 'No plans yet'}</h2>
          <p className="mx-auto mb-0 mt-2 max-w-md text-[15px] text-muted">
            {tab === 'past'
              ? 'Sides you led or played in show up here after the event.'
              : 'Sides you lead, help plan or play in show up here. A faction leader’s join link brings you in.'}
          </p>
        </Card>
      )}
    </main>
  )
}
