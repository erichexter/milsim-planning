import { useEffect, useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { AlertTriangle, Check, Flag, Plus, RotateCw } from 'lucide-react'
import { Invitations } from '@/components/Invitations'
import { Button, Card, Chip, Note } from '@/components/ui'
import { useAccount } from '@/hooks/useAccount'
import { ApiError, get, type MyPlans, type PlanRole, type PlanSummary, type SendReadiness } from '@/lib/api'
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

/** O01's date block: the month over the day, in its own tile. Desktop only; O03 has no tile. */
function DateTile({ on }: { on: string | null }) {
  if (!on) return null
  const d = new Date(`${on}T00:00:00`)
  return (
    <span
      className="hidden h-[72px] w-[72px] shrink-0 flex-col items-center justify-center rounded-[10px] bg-raised md:flex"
      aria-hidden
    >
      <span className="text-[11.5px] font-bold uppercase tracking-wider text-muted">
        {d.toLocaleString('en-US', { month: 'short' })}
      </span>
      <span className="text-[26px] font-bold leading-none">{d.getDate()}</span>
    </span>
  )
}

function ReadinessBar({ readiness }: { readiness: SendReadiness }) {
  const pct = readiness.requiredTotal === 0 ? 0 : Math.round((readiness.requiredReady / readiness.requiredTotal) * 100)
  const ready = readiness.requiredReady === readiness.requiredTotal
  return (
    <div className="order-last w-full md:order-none md:w-[200px] md:shrink-0" data-testid="readiness">
      <div className="hidden text-[11.5px] font-bold uppercase tracking-wider text-muted md:block">Ready to send</div>
      <div
        className="h-1.5 overflow-hidden rounded-full bg-line md:mt-1.5"
        role="progressbar"
        aria-label="Ready to send"
        aria-valuemin={0}
        aria-valuemax={readiness.requiredTotal}
        aria-valuenow={readiness.requiredReady}
      >
        <div className={cn('h-full rounded-full', ready ? 'bg-link' : 'bg-warn')} style={{ width: `${pct}%` }} />
      </div>
      <div className="mt-1.5 text-[14px] text-muted" data-testid="readiness-text">
        {readiness.text}
      </div>
    </div>
  )
}

function PlanCard({ plan }: { plan: PlanSummary }) {
  const status = STATUS[plan.status]
  return (
    <li>
      <Card className="relative flex flex-wrap items-center gap-x-4 gap-y-3 p-4 md:flex-nowrap md:p-5">
        <DateTile on={plan.startsOn} />
        <span className="h-14 w-1.5 shrink-0 rounded-full" style={{ backgroundColor: plan.sideColor }} aria-hidden />
        <div className="min-w-0 flex-1">
          <div className="flex items-center gap-3">
            {/* The whole card is the target (O03): the link's ::after covers the card. The Open button below reaches the same page (O01). */}
            <Link to={`/plans/${plan.id}`} className="truncate text-[17px] font-semibold text-fg no-underline after:absolute after:inset-0 after:content-['']">
              {plan.sideName}
            </Link>
            <Chip tone={status.tone}>{status.label}</Chip>
          </div>
          <div className="truncate text-[14px] text-muted">
            {plan.eventName} · {formatDates(plan.startsOn, plan.endsOn)}
            {plan.fieldName ? ` · ${plan.fieldName}` : ''}
          </div>
          <div className="truncate text-[14px]">
            you are {ROLE_LABEL[plan.myRole]}
            {/* O01 draws the cap on a row the person LEADS: "164 / 200 on Raven" (#1003). A
              * player does not set the cap and cannot act on it, so it is not on their row.
              * A side with no cap shows nothing rather than "164 / —", which reads as a
              * missing number instead of a deliberate one. */}
            {plan.cap !== null && (plan.myRole === 'owner' || plan.myRole === 'coLeader') && (
              <span data-testid="plan-cap" className="text-muted">
                {' · '}
                {plan.onTheSide} / {plan.cap} on {plan.shortName}
              </span>
            )}
          </div>
        </div>
        {/* "Ready to send" (#1050): on O01 it sits right of the row, on O03 it runs full width under it. One
          * element, moved by CSS, so the words are the same on both. The bar is the required checks
          * that are not failing; blue when every one is, amber while some are not. */}
        {plan.readiness && <ReadinessBar readiness={plan.readiness} />}
        {/* O01 puts an Open button on each row. O03 does not: there the whole card is the target,
          * so the button is desktop-only rather than shrunk down. */}
        <Link
          to={`/plans/${plan.id}`}
          aria-label={`Open ${plan.sideName}`}
          className="relative z-10 hidden h-9 items-center rounded-[8px] px-4 text-[14px] font-semibold text-fg no-underline hover:bg-raised md:inline-flex"
        >
          Open
        </Link>
      </Card>
    </li>
  )
}

/**
 * O02: what somebody sees before they have any plans.
 *
 * Every word is read off the board. This screen is where a faction leader decides whether the
 * product is for them, so a sentence that promises something M1 does not ship costs more here
 * than anywhere else.
 */
function FirstRun() {
  const navigate = useNavigate()
  return (
    <div data-testid="first-run" className="mt-10 flex flex-col gap-8">
      <div className="flex flex-col gap-3">
        <h2 className="m-0 text-[32px] font-bold leading-tight">Run your side like a unit</h2>
        <p className="m-0 max-w-[68ch] text-[15.5px] text-muted">
          You lead a faction at an event. Recruit your people, build platoons and squads, write the
          OPORD, draw your map, and send it to BLUFOR Tracking for game day. Nobody else has to use
          BLUFOR.
        </p>
      </div>

      <Card className="flex flex-col gap-4 border-button p-6">
        <div className="flex items-start gap-4">
          <span className="flex h-11 w-11 shrink-0 items-center justify-center rounded-[10px] bg-raised" aria-hidden>
            <Flag size={20} className="text-link" />
          </span>
          <div className="flex flex-col gap-1">
            <h3 className="m-0 text-[21px] font-bold">Plan my side for an event</h3>
            <p className="m-0 max-w-[62ch] text-[14.5px] text-muted">
              Event name, date and field, your side&rsquo;s name, your people. About two minutes,
              then your recruiting link is ready.
            </p>
          </div>
        </div>
        <ul className="m-0 flex list-none flex-col gap-2 p-0 md:flex-row md:gap-10">
          {['Paste names from Facebook', 'Your own cap and waitlist', 'Private to your side'].map((t) => (
            <li key={t} className="flex items-center gap-2 text-[14.5px]">
              <Check size={16} aria-hidden className="shrink-0 text-ok" />
              {t}
            </li>
          ))}
        </ul>
        {/* #993 builds the wizard this opens. Disabled rather than linked to a page that does not
          * exist: a first-run screen whose one button 404s is worse than one that says "not yet". */}
        <Button className="self-start" onClick={() => navigate('/plans/new')}>
            Plan my side
          </Button>
      </Card>

      <div className="flex flex-col gap-6 border-t border-line pt-7">
        <div className="flex flex-col gap-1">
          <h3 className="m-0 text-[15.5px] font-bold">Joining someone&rsquo;s side?</h3>
          <p className="m-0 max-w-[68ch] text-[14.5px] text-muted">
            Open the link your faction leader sent you (Facebook group, group text or email). It
            brings you straight to their side.
          </p>
        </div>
        <div className="flex flex-col gap-1">
          <h3 className="m-0 text-[15.5px] font-bold">Running the whole event at your field?</h3>
          <p className="m-0 max-w-[68ch] text-[14.5px] text-muted">
            For a small field&rsquo;s once-a-year event: copy last year&rsquo;s event, two sides,
            sign-up and gate check-in.
          </p>
          {/* A mailto, not a link: M1 ships no path B screen. Same reasoning as #991. */}
          <a
            href="mailto:support@hexception.com?subject=Running%20my%20field%27s%20annual%20event"
            className="font-semibold no-underline"
          >
            Run your field&rsquo;s annual event →
          </a>
        </div>
      </div>
    </div>
  )
}

function Group({ title, plans }: { title: string; plans: PlanSummary[] }) {
  if (plans.length === 0) return null
  return (
    <section className="mt-8 first:mt-6">
      {/* "SIDES I LEAD · 2": the count is part of the heading on both boards. */}
      <h2 className="mb-3 text-[12px] font-bold uppercase tracking-wider text-muted">
        {title} · {plans.length}
      </h2>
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
  const navigate = useNavigate()
  const [tab, setTab] = useState<'upcoming' | 'past'>('upcoming')
  const account = useAccount({ fresh: true })
  const plans = useQuery({ queryKey: ['plans'], queryFn: () => get<MyPlans>('plans'), retry: 1 })
  const today = new Date().toISOString().slice(0, 10)

  const pick = (list: PlanSummary[]) => list.filter((p) => (tab === 'past' ? isPast(p, today) : !isPast(p, today)))
  const data = plans.data
  /* One place that decides which tab a plan belongs to, so the tab count and the list below it
   * can never disagree. They are the same question asked twice. */
  const count = (t: 'upcoming' | 'past') =>
    data
      ? [data.lead, data.helpPlan, data.playIn]
          .flat()
          .filter((p) => (t === 'past' ? isPast(p, today) : !isPast(p, today))).length
      : 0

  /* BEFORE THE PLANS ARRIVE, the account says what to draw (#1133).
   *
   * The plans query is the slow one. Without this, a new account saw "My plans" and the tabs for as
   * long as it ran, and then they vanished and O02 replaced them. The account is a one-row read, so
   * it usually lands first. Three cases while the plans are still loading:
   *   - the account says no plans: draw O02 now, with no heading and no tabs;
   *   - the account says some plans: draw O04, the list chrome and skeletons;
   *   - the account has not answered: draw the skeletons ALONE, with no heading and no tabs, because
   *     either of the other two screens could be the right one.
   * Only an answer fetched on THIS visit counts. A cached "no plans" from before the person made a
   * side would otherwise show O02 over a side they just built. If the account failed, fall back to
   * the old behaviour (chrome and skeletons) rather than a blank page. Once the plans arrive they
   * decide, as before. */
  const hint = account.isFetchedAfterMount ? account.data?.hasAnyPlan : undefined
  const hintPending = plans.isPending && hint === undefined && !account.isError
  const hintFirstRun = plans.isPending && hint === false

  /* FIRST RUN is "no plans at all", not "this tab is empty".
   *
   * O02 drops the heading, the tabs and the corner button: somebody with nothing has no list to
   * title and nothing to filter, and the page's whole job is to explain the product. A person
   * whose Upcoming tab is empty but who has past plans is NOT on their first run -- they get the
   * list chrome and an empty-tab message. */
  const firstRun =
    (data !== undefined && data.lead.length + data.helpPlan.length + data.playIn.length === 0) || hintFirstRun

  const empty = data && pick(data.lead).length + pick(data.helpPlan).length + pick(data.playIn).length === 0

  return (
    <main className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-8 md:px-6 md:pt-10">
      {/* O02 has no title and no corner button: nothing to title, nothing to add to. */}
      {!firstRun && !hintPending && (
        <>
          <div className="flex flex-wrap items-center justify-between gap-4">
            <h1 className="m-0 text-[30px] font-bold">My plans</h1>
            {/* O01 labels this button. O03 draws it as a round +, because the label would take
              * most of the width on a phone. Same action. */}
            <Button onClick={() => navigate('/plans/new')} className="hidden md:inline-flex">
              <Plus size={18} aria-hidden /> Plan my side for an event
            </Button>
            <Button
              onClick={() => navigate('/plans/new')}
              aria-label="Plan my side for an event"
              className="h-11 w-11 rounded-full p-0 md:hidden"
            >
              <Plus size={20} aria-hidden />
            </Button>
          </div>
          
        </>
      )}

      {account.data && !account.data.emailConfirmed && (
        <Note tone="info" className="mt-5">
          Confirm your email to take your place on a side. <Link to="/confirm-email?next=/plans">Confirm it now</Link>
        </Note>
      )}

      {/* No tabs on the first run: there is nothing to filter.
        *
        * O01 underlines the active tab. O03 uses a segmented control, which is why the classes
        * change at md rather than the markup: one tablist, two looks, so the keyboard and the
        * screen reader see the same thing at both widths. */}
      {!firstRun && !hintPending && (
      <div
        role="tablist"
        aria-label="When"
        className="mt-6 flex gap-1 rounded-[10px] bg-raised p-1 md:gap-7 md:rounded-none md:border-b md:border-line md:bg-transparent md:p-0"
      >
        {(['upcoming', 'past'] as const).map((t) => (
          <button
            key={t}
            role="tab"
            aria-selected={tab === t}
            onClick={() => setTab(t)}
            className={cn(
              'relative flex-1 rounded-[8px] py-2 text-[15.5px] md:-mb-px md:flex-none md:rounded-none md:py-0 md:pb-3',
              tab === t
                ? 'bg-panel font-semibold text-fg md:bg-transparent md:after:absolute md:after:inset-x-0 md:after:bottom-0 md:after:h-[3px] md:after:rounded-full md:after:bg-button'
                : 'text-muted hover:text-fg',
            )}
          >
            {t === 'upcoming' ? 'Upcoming' : 'Past'}
            {/* O01 puts a count beside each tab. O03 does not, so it is desktop only. */}
            {data && (
              <span className="ml-2 hidden rounded-full bg-raised px-2 py-0.5 text-[12px] font-semibold text-muted md:inline">
                {count(t)}
              </span>
            )}
          </button>
        ))}
      </div>
      )}

      {/*
        Invitations sit above the lists and draw nothing when there are none, so the page is unchanged
        for almost everybody. Above, because an unanswered invitation is the one thing on this page that
        is waiting on the person rather than the other way round (M0 review M2).
      */}
      <Invitations />

      {plans.isPending && !hintFirstRun && <Loading />}
      {plans.isError && <LoadError error={plans.error} onRetry={() => plans.refetch()} />}
      {data && !empty && (
        <>
          <Group title="Sides I lead" plans={pick(data.lead)} />
          <Group title="Sides I help plan" plans={pick(data.helpPlan)} />
          <Group title="I play in" plans={pick(data.playIn)} />
        </>
      )}
      {data && empty && tab === 'past' && (
        <Card className="mt-6 p-8 text-center">
          <h2 className="m-0 text-[19px] font-bold">No past plans</h2>
          <p className="mx-auto mb-0 mt-2 max-w-md text-[15px] text-muted">
            Sides you led or played in show up here after the event.
          </p>
        </Card>
      )}

      {/* O02, the first run. An account with nothing gets the explanation, not an empty list. */}
      {((data && empty && tab === 'upcoming') || hintFirstRun) && <FirstRun />}

      {/* O01 carries the small-field line below the lists as well, not only on the first run.
        * A mailto, not a link: M1 ships no path B screen (#991 took the same decision). */}
      {data && !empty && (
        <p className="mt-10 text-[14px]">
          <span className="text-muted">Running the whole event at your field? </span>
          <a
            href="mailto:support@hexception.com?subject=Running%20my%20field%27s%20annual%20event"
            className="font-semibold no-underline"
          >
            Run your field&rsquo;s annual event →
          </a>
        </p>
      )}
    </main>
  )
}
