import { type ReactNode } from 'react'
import { Link, NavLink, Outlet, useParams } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import {
  BookOpen,
  ChevronLeft,
  Home,
  QrCode,
  Layers,
  Map,
  GitPullRequest,
  Megaphone,
  Radio,
  Settings,
  Send,
  Users,
  UserPlus,
  type LucideIcon,
} from 'lucide-react'
import { Note } from './ui'
import { NoAccessCard } from './PlanNoAccess'
import { PlanContext, usePlan } from '@/hooks/usePlan'
import { get, ApiError, type OverviewView } from '@/lib/api'
import { cn } from '@/lib/utils'

/**
 * The faction workspace shell (E01/E02, #1009): the sidebar on a desktop, a tab strip on a phone, and
 * the plan sub-page inside it. Every plan page lands here, so the chrome around Recruiting, Roster and
 * the overview is one component.
 *
 * It loads the overview once and shares it through {@link PlanContext}, so the sidebar's change-request
 * badge and the Overview page read the same numbers from one request. Anyone on the side may open it
 * (the API answers Player and above); editing routes guard themselves with {@link RequireStaff}.
 */

type NavItem = { to: string; label: string; icon: LucideIcon; end?: boolean; badge?: (v: OverviewView) => number }

/* M1a ships Overview, Recruiting and Roster. The later features (Change requests, Units, Briefing,
 * Map, Radio, Announcements, Send to Tracking) are drawn on the board but not built yet, so they are
 * left out until the issue that builds each adds its row here — the same rule the readiness panel
 * follows (#1009 acceptance: "later features hidden until they exist"). */
const NAV: NavItem[] = [
  { to: '', label: 'Overview', icon: Home, end: true },
  { to: 'recruiting', label: 'Recruiting', icon: UserPlus },
  { to: 'roster', label: 'Roster', icon: Users },
  /* R05 (#1038, #1246): the board draws "Change requests 3". The count is the one the overview already holds. */
  { to: 'change-requests', label: 'Change requests', icon: GitPullRequest, badge: (v) => v.counts.changeRequestsWaiting },
  /* H01, the Units builder (#1020). Editing is staff only (RequireStaff on the route); the link shows
   * for everyone on the side because H03 (#1021) adds a read-only view for a unit leader. */
  { to: 'units', label: 'Units', icon: Layers },
  { to: 'map', label: 'Map', icon: Map },
  { to: 'send', label: 'Send to Tracking', icon: Send },
  { to: 'briefing', label: 'Briefing', icon: BookOpen },
  /* CM2 (#1032) and CM1 (#1034). Both pages are built, and the API filters them by role, so every role may open them (#1246). */
  { to: 'radio', label: 'Radio', icon: Radio },
  { to: 'announcements', label: 'Announcements', icon: Megaphone },
]

/* What a plain player sees (#1245): their own pages only. The staff rows (Overview, Recruiting, Roster,
 * Units, Send, Settings) would lead to pages the API refuses, so they are not drawn at all. */
const PLAYER_NAV: NavItem[] = [
  { to: 'home', label: 'My place', icon: Home },
  { to: 'briefing/read', label: 'Briefing', icon: BookOpen },
  { to: 'map/player', label: 'Map', icon: Map },
  { to: 'radio', label: 'Radio', icon: Radio },
  { to: 'announcements', label: 'Announcements', icon: Megaphone },
]

export function PlanWorkspace() {
  const { planId = '' } = useParams()
  /* #1245: the staff overview refuses a plain player (403), and every plan page sits inside this shell,
   * so a player could open none of them. Load the small shell view first (it answers any role on the
   * side), and load the staff overview only when that view says the reader is a unit leader or staff. */
  const shell = useQuery({
    queryKey: ['overview-shell', planId],
    queryFn: () => get<OverviewView>(`/plans/${planId}/overview/player`),
    enabled: !!planId,
    staleTime: 15_000,
  })
  const isPlayer = shell.data?.myRole === 'player'
  const full = useQuery({
    queryKey: ['overview', planId],
    queryFn: () => get<OverviewView>(`/plans/${planId}/overview`),
    enabled: !!planId && !!shell.data && !isPlayer,
    // The shell stays mounted across the plan's sub-pages, so one fetch serves them all. A mutation
    // on another page invalidates this key when it changes a count.
    staleTime: 15_000,
  })
  const data = isPlayer ? shell.data : full.data
  const isError = shell.isError || (!isPlayer && full.isError)
  const error = shell.isError ? shell.error : full.error

  if (isError) {
    const notFound = error instanceof ApiError && error.status === 404
    return (
      <main className="mx-auto w-full max-w-[1120px] px-4 pb-16 pt-8 md:px-6 md:pt-10">
        <Note tone="error">
          {notFound ? 'This plan does not exist, or you are not on it.' : 'The plan could not be loaded.'}
        </Note>
      </main>
    )
  }
  if (!data) return <div data-testid="plan-loading" className="h-40" aria-busy="true" aria-label="Loading the plan" />

  return (
    <PlanContext.Provider value={data}>
      <div className="mx-auto flex w-full max-w-[1320px] flex-col md:flex-row">
        <PlanSidebar planId={planId} view={data} />
        <PlanTabs planId={planId} view={data} />
        <div className="min-w-0 flex-1">
          <Outlet />
        </div>
      </div>
    </PlanContext.Provider>
  )
}

function statusChip(view: OverviewView) {
  /* A send that is running or stopped says so under the side's name, from every page (G04): the leader
   * should not have to remember to look. */
  if (view.sendState === 'stopped') return { label: 'Sending stopped', dot: 'bg-err', text: 'text-err' }
  if (view.sendState === 'sending') return { label: 'Sending', dot: 'bg-warn', text: 'text-warn' }
  switch (view.facts.status) {
    case 'Recruiting':
      return { label: 'Recruiting', dot: 'bg-link', text: 'text-link' }
    case 'InTracking':
      return { label: 'In Tracking', dot: 'bg-ok', text: 'text-ok' }
    case 'Ended':
      return { label: 'Ended', dot: 'bg-muted', text: 'text-muted' }
    default:
      return { label: 'Draft', dot: 'bg-muted', text: 'text-muted' }
  }
}

/** The waiting count beside a nav label. Nothing is drawn for zero, so a quiet side shows no badge. The words are for a screen reader. */
function NavBadge({ n }: { n?: number }) {
  if (!n) return null
  return (
    <span data-testid="nav-badge" className="ml-auto rounded-full bg-warn px-1.5 text-[11.5px] font-bold leading-[18px] text-ink">
      {n}
      <span className="sr-only"> waiting</span>
    </span>
  )
}

function PlanSidebar({ planId, view }: { planId: string; view: OverviewView }) {
  const chip = statusChip(view)
  const link = (to: string) => (to ? `/plans/${planId}/${to}` : `/plans/${planId}`)
  const isPlayer = view.myRole === 'player'

  return (
    <aside data-print-hide className="sticky top-14 hidden h-[calc(100vh-56px)] w-60 shrink-0 flex-col gap-1 overflow-y-auto border-r border-line px-3 py-5 md:flex">
      <Link to="/plans" className="mb-2 flex items-center gap-1 px-2 text-[13px] text-muted no-underline hover:text-fg">
        <ChevronLeft size={14} aria-hidden /> My plans
      </Link>
      <div className="mb-3 border-l-2 px-2" style={{ borderColor: view.facts.sideColor }}>
        <div className="truncate text-[15px] font-bold leading-tight">{view.facts.sideName}</div>
        <div className="truncate text-[12px] text-muted">BLUFOR · {view.facts.eventName}</div>
        <span className={cn('mt-1.5 inline-flex items-center gap-1.5 text-[11px] font-bold uppercase tracking-wide', chip.text)}>
          <span className={cn('h-1.5 w-1.5 rounded-full', chip.dot)} aria-hidden /> {chip.label}
        </span>
      </div>

      {(isPlayer ? PLAYER_NAV : NAV.filter((n) => n.to !== 'send')).map(({ to, label, icon: Icon, end, badge }) => (
        <NavLink
          key={label}
          to={link(to)}
          end={end}
          className={({ isActive }) =>
            cn(
              'flex items-center gap-2.5 rounded-control px-2.5 py-2 text-[14px] no-underline',
              isActive ? 'bg-raised font-semibold text-fg' : 'text-muted hover:bg-raised hover:text-fg',
            )
          }
        >
          <Icon size={17} aria-hidden /> {label}
          <NavBadge n={badge?.(view)} />
        </NavLink>
      ))}

      {/* G05 (#1069): the check-in list exists only once the side is in Tracking. */}
      {!isPlayer && view.facts.status === 'InTracking' && (
        <NavLink
          to={link('game-day')}
          className={({ isActive }) =>
            cn(
              'flex items-center gap-2.5 rounded-control px-2.5 py-2 text-[14px] no-underline',
              isActive ? 'bg-raised font-semibold text-fg' : 'text-muted hover:bg-raised hover:text-fg',
            )
          }
        >
          <QrCode size={17} aria-hidden /> Game day
        </NavLink>
      )}

      {!isPlayer && (
        <>
      {/* The handoff gets its own place under the sections, as the board draws it (#1050). */}
      <NavLink
        to={link(view.facts.status === 'InTracking' ? 'tracking' : 'send')}
        className={({ isActive }) =>
          cn(
            'mt-1 flex items-center gap-2.5 rounded-control border px-2.5 py-2 text-[14px] font-semibold no-underline',
            isActive ? 'border-ok bg-ok-bg text-ok' : 'border-transparent text-ok hover:bg-ok-bg',
          )
        }
      >
        <Send size={17} aria-hidden /> {view.facts.status === 'InTracking' ? 'Tracking' : 'Send to Tracking'}
      </NavLink>

      <div className="mt-auto border-t border-line pt-2">
        <NavLink
          to={link('settings')}
          className={({ isActive }) =>
            cn(
              'flex items-center gap-2.5 rounded-control px-2.5 py-2 text-[14px] no-underline',
              isActive ? 'bg-raised font-semibold text-fg' : 'text-muted hover:bg-raised hover:text-fg',
            )
          }
        >
          <Settings size={17} aria-hidden /> Faction settings
        </NavLink>
      </div>
        </>
      )}
    </aside>
  )
}

/** The phone tab strip (E02). The plan title block, then a scrolling row of the built sections. */
function PlanTabs({ planId, view }: { planId: string; view: OverviewView }) {
  const chip = statusChip(view)
  const link = (to: string) => (to ? `/plans/${planId}/${to}` : `/plans/${planId}`)
  return (
    <div data-print-hide className="border-b border-line px-4 pt-4 md:hidden">
      <div className="border-l-2 pl-2.5" style={{ borderColor: view.facts.sideColor }}>
        <h1 className="text-[20px] font-bold leading-tight">{view.facts.sideName}</h1>
        <p className="truncate text-[12.5px] text-muted">BLUFOR · {view.facts.eventName}</p>
        <span className={cn('mt-1 inline-flex items-center gap-1.5 text-[11px] font-bold uppercase tracking-wide', chip.text)}>
          <span className={cn('h-1.5 w-1.5 rounded-full', chip.dot)} aria-hidden /> {chip.label}
        </span>
      </div>
      {/* `relative` is load-bearing: the badge's sr-only text is position:absolute. Without a positioned
          ancestor inside this scroller it escapes the clip and the whole page scrolls sideways at 390. */}
      <nav aria-label="Plan sections" className="relative mt-3 flex gap-5 overflow-x-auto">
        {(view.myRole === 'player' ? PLAYER_NAV : NAV).map(({ to, label, end, badge }) => (
          <NavLink
            key={label}
            to={link(to)}
            end={end}
            className={({ isActive }) =>
              cn(
                'whitespace-nowrap border-b-2 pb-2 text-[15px] no-underline',
                isActive ? 'border-button font-semibold text-fg' : 'border-transparent text-muted',
              )
            }
          >
            {label}
            <NavBadge n={badge?.(view)} />
          </NavLink>
        ))}
      </nav>
    </div>
  )
}

/**
 * E03. An edit route open to a unit leader shows the "Roster editing is for BARON and his co-leaders"
 * card instead of the editor. The overview already told us the reader's role, so this never flashes the
 * editor first. Owners and co-leaders pass straight through.
 */
export function RequireStaff({ children }: { children: ReactNode }) {
  const view = usePlan()
  if (view.myRole === 'owner' || view.myRole === 'coLeader') return <>{children}</>
  return <PlanNoAccess view={view} />
}

function PlanNoAccess({ view }: { view: OverviewView }) {
  // Lazy import keeps the card next to the guard without a separate module to wire up.
  const owner = view.leaders.find((l) => l.roleLabel === 'Faction leader')
  const ownerName = owner?.callsign ?? firstName(owner?.name) ?? 'the faction leader'
  return <NoAccessCard shortName={view.facts.shortName} sideName={view.facts.sideName} ownerName={ownerName} myRole={view.myRole} />
}

function firstName(name?: string) {
  if (!name) return undefined
  return name.split(/\s+/)[0]
}
