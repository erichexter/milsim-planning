import { useState } from 'react'
import { Link } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import {
  Activity,
  AlertTriangle,
  BookOpen,
  Check,
  Eye,
  Flag,
  GitPullRequest,
  Layers,
  Link2,
  Mail,
  Map as MapIcon,
  Users,
  type LucideIcon,
} from 'lucide-react'
import { Card } from '@/components/ui'
import { usePlan } from '@/hooks/usePlan'
import { get, type OverviewActivity, type OverviewView, type ReadinessRow, type SendJobView } from '@/lib/api'
import { cn } from '@/lib/utils'
import { HoldBanner, ScheduledSendCard } from './SendPage'

/**
 * The faction overview (E01/E02, #1009): the facts banner, the four counts, the readiness panel, the
 * leaders and the recent activity. It reads the overview the workspace already loaded, so opening the
 * side costs one request.
 */
export function OverviewPage() {
  const view = usePlan()
  const f = view.facts
  const isStaff = view.myRole === 'owner' || view.myRole === 'coLeader'
  // G02b (#1369): a scheduled or held send shows here too, not only on /send. Same query as the send page,
  // so a change made in either place shows in both. Only staff can read the send.
  const job = useQuery({
    queryKey: ['send-job', view.planId],
    queryFn: () => get<SendJobView | undefined>(`/plans/${view.planId}/send`).then((j) => j ?? null),
    enabled: isStaff,
    refetchInterval: (q) => (q.state.data?.state === 'scheduled' ? 30000 : false),
  })
  const scheduled = job.data?.state === 'scheduled' && job.data.schedule ? { job: job.data, schedule: job.data.schedule } : null

  return (
    <main data-testid="overview" className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-6 md:px-8 md:pt-8">
      {scheduled && <HoldBanner planId={view.planId} schedule={scheduled.schedule} className="mb-5" />}
      <Header view={view} isStaff={isStaff} />
      {scheduled && <ScheduledSendCard planId={view.planId} job={scheduled.job} schedule={scheduled.schedule} side={f.shortName} />}
      {isStaff && <FactsBanner view={view} />}

      <div className="mt-4 grid grid-cols-1 gap-3 min-[400px]:grid-cols-2 lg:grid-cols-4">
        <Stat label={`Signed up for ${f.shortName}`} value={view.counts.signedUp}
          foot={view.counts.cap !== null ? `of ${view.counts.cap} ${f.shortName} places (your cap)` : 'no cap set'}
          bar={view.counts.cap !== null ? view.counts.signedUp / view.counts.cap : null} testid="stat-signed-up" />
        <Stat label="In a squad" value={view.counts.inASquad}
          foot={view.counts.notAssigned > 0 ? `${view.counts.notAssigned} not assigned yet` : 'everyone is assigned'}
          bar={view.counts.signedUp > 0 ? view.counts.inASquad / view.counts.signedUp : null} />
        <Stat label="Change requests" value={view.counts.changeRequestsWaiting}
          foot={view.counts.changeRequestsWaiting > 0 ? 'waiting for you' : 'none waiting'}
          to={`/plans/${view.planId}/change-requests`}
          footTone={view.counts.changeRequestsWaiting > 0 ? 'warn' : undefined} />
        <Stat label="Days to the event" value={view.counts.daysToEvent ?? '—'}
          foot={eventFoot(f)} />
      </div>

      <div className="mt-4 grid grid-cols-1 gap-4 lg:grid-cols-[1fr_340px] [&>*]:min-w-0">
        <Readiness view={view} isStaff={isStaff} scheduled={scheduled !== null} />
        <div className="flex flex-col gap-4">
          <Leaders view={view} isStaff={isStaff} />
          <RecentActivity items={view.activity} />
        </div>
      </div>

      <p className="mt-4 flex items-start gap-2 rounded-note border border-info-line bg-info-bg px-3.5 py-2.5 text-[13px] text-fg lg:hidden">
        <Activity size={15} aria-hidden className="mt-px shrink-0 text-link" />
        Sending and the map editor need a computer; you can move players here.
      </p>
    </main>
  )
}

function Header({ view, isStaff }: { view: OverviewView; isStaff: boolean }) {
  const f = view.facts
  return (
    <div className="flex flex-wrap items-start justify-between gap-3">
      <div className="min-w-0">
        <h1 className="text-[26px] font-bold leading-tight tracking-tight">
          {f.sideName} <span className="text-muted">· BLUFOR</span>
        </h1>
        <p className="mt-1 text-[13px] text-muted">{subtitle(f)}</p>
      </div>
      {isStaff && (
        <div className="flex max-w-full flex-wrap gap-2">
          {f.joinSlug && <CopyLink slug={f.joinSlug} shortName={f.shortName} />}
          <Link
            to={`/plans/${view.planId}/roster`}
            className="inline-flex h-9 items-center gap-2 rounded-control border border-control px-4 text-[14px] font-semibold text-fg no-underline hover:bg-raised"
          >
            <Eye size={15} aria-hidden /> Player view
          </Link>
        </div>
      )}
    </div>
  )
}

function CopyLink({ slug, shortName }: { slug: string; shortName: string }) {
  const [copied, setCopied] = useState(false)
  async function copy() {
    try {
      await navigator.clipboard.writeText(`https://${window.location.host}/plan/join/${slug}`)
      setCopied(true)
      setTimeout(() => setCopied(false), 2000)
    } catch {
      /* Some in-app browsers refuse the clipboard; the recruiting page shows the link as text. */
    }
  }
  return (
    <button
      type="button"
      onClick={copy}
      className="inline-flex h-9 items-center gap-2 rounded-control border border-control px-4 text-[14px] font-semibold text-fg hover:bg-raised"
    >
      {copied ? <Check size={15} aria-hidden /> : <Link2 size={15} aria-hidden />} Copy {shortName} link
    </button>
  )
}

function FactsBanner({ view }: { view: OverviewView }) {
  const f = view.facts
  const bits = [f.eventName, f.fieldName, datesLine(f)].filter(Boolean)
  return (
    <div className="mt-4 flex items-center gap-3 rounded-note border border-line bg-raised/40 px-4 py-2.5">
      <Flag size={15} aria-hidden className="shrink-0 text-muted" />
      <p className="min-w-0 flex-1 truncate text-[13px] text-muted">
        <span className="text-fg/80">Event facts you typed in:</span> {bits.join(' · ')}. Tickets are the event's.
      </p>
      <Link to={`/plans/${view.planId}/settings`} className="shrink-0 text-[13px] font-semibold text-link no-underline hover:underline">
        Edit
      </Link>
    </div>
  )
}

function Stat({
  label,
  value,
  foot,
  footTone,
  bar,
  testid,
  to,
}: {
  label: string
  value: number | string
  foot: string
  footTone?: 'warn'
  bar?: number | null
  testid?: string
  /** R05 (#1246): the count is a link to the list it counts. */
  to?: string
}) {
  return (
    <Card className={cn('flex flex-col gap-1 p-4', to && 'relative')} data-testid={testid}>
      <span className="text-[11px] font-bold uppercase tracking-wide text-muted">
        {to ? <Link to={to} className="text-muted no-underline after:absolute after:inset-0 after:content-[''] hover:text-fg">{label}</Link> : label}
      </span>
      <span className="font-mono text-[30px] leading-none tracking-tight">{value}</span>
      {bar !== null && bar !== undefined && (
        <div className="mt-1 h-1.5 overflow-hidden rounded-full bg-raised" role="presentation">
          <div className="h-full rounded-full bg-ok" style={{ width: `${Math.min(100, Math.round(bar * 100))}%` }} />
        </div>
      )}
      <span className={cn('mt-0.5 text-[12px]', footTone === 'warn' ? 'text-warn' : 'text-muted')}>{foot}</span>
    </Card>
  )
}

const READINESS_ICON: Record<string, LucideIcon> = {
  facts: Flag,
  recruiting: Users,
  roster: Users,
  units: Layers,
  briefing: BookOpen,
  map: MapIcon,
  radio: Mail,
}

function Readiness({ view, isStaff, scheduled }: { view: OverviewView; isStaff: boolean; scheduled: boolean }) {
  const f = view.facts
  const todo = view.readiness.filter((r) => r.state !== 'ok').length
  return (
    <Card className="flex flex-col p-5" data-testid="readiness">
      {/* A scheduled send is already on its way (#1369): no "ready to send?" question, and no second way to start one. */}
      <h2 className="text-[16px] font-semibold">{scheduled ? `${f.shortName} readiness` : `Ready to send ${f.shortName} to Tracking?`}</h2>
      <p className="mt-1 text-[13px] text-muted">
        {scheduled
          ? `The scheduled send reads the plan when it runs, so ${f.shortName}'s edits until then go in.`
          : `Sending creates ${f.shortName}'s game in BLUFOR Tracking. Only ${f.shortName} is sent.`}
      </p>

      <ul className="mt-4 flex flex-col divide-y divide-line">
        {view.readiness.map((row) => (
          <ReadinessRowView key={row.key} row={row} planId={view.planId} />
        ))}
      </ul>

      {/* The send is built (G01, #1050), so this line points at it (M2 review M4). The old copy said "Send to
       * Tracking opens in a later update", which was false, and the landing page shows this card. Only staff
       * can send (routes.tsx: RequireStaff on send), so a unit leader gets text, not a link they cannot use. */}
      <div className="mt-4 flex flex-wrap items-center gap-x-2 gap-y-1 rounded-note border border-line bg-raised/50 px-3.5 py-2.5 text-[13px] text-muted" data-testid="readiness-send">
        <AlertTriangle size={15} aria-hidden className="shrink-0 text-muted" />
        <span>{todo === 0 ? 'Every item is ready.' : `${todo} item${todo === 1 ? '' : 's'} still to do.`}</span>
        {scheduled ? (
          <span>The send is scheduled. Change or cancel it in the card above.</span>
        ) : isStaff ? (
          <Link to={`/plans/${view.planId}/send`} className="font-semibold text-link hover:underline">
            Check and send {f.shortName} to Tracking
          </Link>
        ) : (
          <span>The faction leader sends {f.shortName} to Tracking.</span>
        )}
      </div>
    </Card>
  )
}

function ReadinessRowView({ row, planId }: { row: ReadinessRow; planId: string }) {
  const Icon = READINESS_ICON[row.key] ?? Flag
  const ok = row.state === 'ok'
  return (
    <li className="flex items-center gap-3 py-2.5">
      <span className={cn('grid h-6 w-6 shrink-0 place-items-center rounded-full', ok ? 'text-ok' : 'text-warn')} aria-hidden>
        {ok ? <Check size={17} /> : <AlertTriangle size={16} />}
      </span>
      <Icon size={15} aria-hidden className="shrink-0 text-muted" />
      <span className="min-w-0 flex-1">
        <span className="block text-[14px] font-medium text-fg">{row.title}</span>
        <span className="block truncate text-[12.5px] text-muted">{row.detail}</span>
      </span>
      {row.actionLabel && row.actionPath && (
        <Link
          to={`/plans/${planId}/${row.actionPath}`}
          className={cn('shrink-0 text-[13px] font-semibold no-underline hover:underline', ok ? 'text-link' : 'text-warn')}
        >
          {row.actionLabel}
        </Link>
      )}
    </li>
  )
}

function Leaders({ view, isStaff }: { view: OverviewView; isStaff: boolean }) {
  return (
    <Card className="flex flex-col gap-3 p-5" data-testid="leaders">
      <div className="flex items-center justify-between">
        <h2 className="text-[15px] font-semibold">Leaders</h2>
        {isStaff && (
          <Link to={`/plans/${view.planId}/settings`} className="text-[13px] font-semibold text-link no-underline hover:underline">
            Manage
          </Link>
        )}
      </div>
      <ul className="flex flex-col gap-3">
        {view.leaders.map((l) => (
          <li key={l.accountId} className="flex items-center gap-3">
            <span className="grid h-8 w-8 shrink-0 place-items-center rounded-full bg-avatar-bg text-[11px] font-bold text-lime">
              {(l.callsign ?? l.name).slice(0, 2).toUpperCase()}
            </span>
            <span className="min-w-0">
              <span className="block truncate text-[14px] font-semibold">
                {l.callsign ? `${l.callsign}${l.name ? ` · ${l.name}` : ''}` : l.name}
              </span>
              <span className="block text-[12px] text-muted">{l.roleLabel}</span>
            </span>
          </li>
        ))}
      </ul>
      {view.leaderTotal > view.leaders.length && (
        <p className="text-[12px] text-muted">and {view.leaderTotal - view.leaders.length} more</p>
      )}
    </Card>
  )
}

const ACTIVITY_ICON: Record<string, LucideIcon> = {
  flag: Flag,
  users: Users,
  'user-plus': Users,
  'git-pull-request': GitPullRequest,
  layers: Layers,
  'book-open': BookOpen,
  map: MapIcon,
  mail: Mail,
  activity: Activity,
}

function RecentActivity({ items }: { items: OverviewActivity[] }) {
  return (
    <Card className="flex flex-col gap-3 p-5" data-testid="activity">
      <h2 className="text-[15px] font-semibold">Recent activity</h2>
      {items.length === 0 ? (
        <p className="text-[13px] text-muted">Nothing has happened on this side yet.</p>
      ) : (
        <ul className="flex flex-col gap-3">
          {items.map((a, i) => {
            const Icon = ACTIVITY_ICON[a.icon] ?? Activity
            return (
              <li key={i} className="flex items-start gap-3">
                <Icon size={15} aria-hidden className="mt-0.5 shrink-0 text-muted" />
                <span className="min-w-0 flex-1">
                  <span className="block text-[13px] leading-snug text-fg">{a.text}</span>
                  <span className="block text-[11.5px] text-muted">{timeAgo(a.at)}</span>
                </span>
              </li>
            )
          })}
        </ul>
      )}
    </Card>
  )
}

// ── small formatters ──────────────────────────────────────────────────────────

function subtitle(f: OverviewView['facts']): string {
  return [f.eventName, datesLine(f), f.fieldName].filter(Boolean).join(' · ')
}

function datesLine(f: OverviewView['facts']): string {
  if (!f.startsOn) return ''
  const s = new Date(f.startsOn + 'T00:00:00')
  const start = s.toLocaleDateString(undefined, { month: 'short', day: 'numeric' })
  if (f.endsOn && f.endsOn !== f.startsOn) {
    const e = new Date(f.endsOn + 'T00:00:00')
    const end = e.toLocaleDateString(undefined, { month: 'short', day: 'numeric' })
    return `${start}–${end.replace(/^\w+ /, (m) => (e.getMonth() === s.getMonth() ? '' : m))}, ${s.getFullYear()}`
  }
  return `${start}, ${s.getFullYear()}`
}

function eventFoot(f: OverviewView['facts']): string {
  if (!f.startsOn) return 'no date set'
  const s = new Date(f.startsOn + 'T00:00:00')
  const day = s.toLocaleDateString(undefined, { weekday: 'short', month: 'short', day: 'numeric' })
  return f.gateOpensAtTime ? `${day}, gate ${hhmm(f.gateOpensAtTime)}` : day
}

function hhmm(t: string): string {
  return t.slice(0, 5)
}

function timeAgo(iso: string): string {
  const then = new Date(iso).getTime()
  const mins = Math.round((Date.now() - then) / 60000)
  if (mins < 1) return 'just now'
  if (mins < 60) return `${mins} min ago`
  const hrs = Math.round(mins / 60)
  if (hrs < 24) return `${hrs} h ago`
  const days = Math.round(hrs / 24)
  if (days < 30) return `${days} d ago`
  return new Date(iso).toLocaleDateString(undefined, { month: 'short', day: 'numeric' })
}
