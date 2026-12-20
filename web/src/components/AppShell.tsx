import { useEffect, useRef, useState, type ReactNode } from 'react'
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Bell, ChevronDown, ChevronsUpDown, LayoutList, LifeBuoy, LogOut, MapPin, Settings } from 'lucide-react'
import { BluforMark } from './ui'
import { OfflineBanner } from './OfflineBanner'
import { useAccount } from '@/hooks/useAccount'
import { useSession } from '@/hooks/useSession'
import { get, type MyField } from '@/lib/api'
import { clearSession, lastEmail } from '@/lib/session'
import { cn, initials } from '@/lib/utils'

/** Tracking web, same origin. */
export const TRACKING_URL = '/airsoft/'

/**
 * The product switcher (DS2): "Planning · Tracking". Planning is this app; Tracking is a plain link to
 * Tracking web on the same origin, where the same session is already signed in. On a phone it folds into
 * "BLUFOR Planning ⌃" (A03).
 */
export function ProductSwitcher() {
  const [open, setOpen] = useState(false)
  const ref = useRef<HTMLDivElement>(null)
  useEffect(() => {
    if (!open) return
    const close = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) setOpen(false)
    }
    document.addEventListener('mousedown', close)
    return () => document.removeEventListener('mousedown', close)
  }, [open])

  return (
    <>
      <nav aria-label="BLUFOR products" className="hidden items-center rounded-full border border-line bg-ink p-[3px] md:flex">
        <span aria-current="page" className="rounded-full bg-raised px-4 py-1 text-[14px] font-semibold text-fg">
          Planning
        </span>
        <a href={TRACKING_URL} className="rounded-full px-4 py-1 text-[14px] text-muted no-underline hover:text-fg">
          Tracking
        </a>
      </nav>
      <div className="relative md:hidden" ref={ref}>
        <button
          type="button"
          className="flex items-center gap-1 text-[16px] text-muted"
          aria-haspopup="menu"
          aria-expanded={open}
          onClick={() => setOpen((o) => !o)}
        >
          Planning <ChevronsUpDown size={15} aria-hidden />
        </button>
        {open && (
          <div role="menu" className="absolute left-0 top-8 z-30 w-44 rounded-note border border-line bg-panel p-1 shadow-xl">
            <span role="menuitem" aria-current="page" className="block rounded-control bg-raised px-3 py-2 text-fg">
              Planning
            </span>
            <a role="menuitem" href={TRACKING_URL} className="block rounded-control px-3 py-2 text-muted no-underline hover:text-fg">
              Tracking
            </a>
          </div>
        )}
      </div>
    </>
  )
}

function Brand() {
  return (
    <Link to="/plans" className="flex items-center gap-2.5 text-fg no-underline" aria-label="BLUFOR Planning home">
      <BluforMark size={24} />
      <span className="text-[17px] font-bold tracking-tight">BLUFOR</span>
    </Link>
  )
}

function UserMenu() {
  const account = useAccount()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const [open, setOpen] = useState(false)
  const ref = useRef<HTMLDivElement>(null)
  useEffect(() => {
    if (!open) return
    const close = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) setOpen(false)
    }
    document.addEventListener('mousedown', close)
    return () => document.removeEventListener('mousedown', close)
  }, [open])

  const a = account.data
  /* "Your fields" is for a person on some field's staff (M3 review M3). A path A leader or a plain player never sees
   * it, so path B changes no path A screen. Same query key as the Fields page, so the list is read once. A failed
   * read hides the item: the page is still reachable by its address. */
  const fields = useQuery({ queryKey: ['fields'], queryFn: () => get<MyField[]>('/fields'), staleTime: 60_000, retry: false })
  const runsAField = (fields.data?.length ?? 0) > 0
  const label = a ? (a.displayName?.trim().split(/\s+/)[0] ?? a.email.split('@')[0]) : '…'

  const signOut = () => {
    // The shell sends a signed-out visitor to the sign-in page by itself; the notice rides in
    // sessionStorage so that redirect and this one cannot race.
    try {
      sessionStorage.setItem('blufor_notice', 'signedOut')
    } catch {
      /* storage blocked: no notice */
    }
    clearSession()
    queryClient.clear()
    navigate('/sign-in', { replace: true })
  }

  return (
    <div className="relative" ref={ref}>
      <button
        type="button"
        onClick={() => setOpen((o) => !o)}
        aria-haspopup="menu"
        aria-expanded={open}
        aria-label="Account menu"
        className="flex items-center gap-2 rounded-full py-1 pl-1 pr-2 text-fg hover:bg-raised"
      >
        <span className="flex h-8 w-8 items-center justify-center rounded-full bg-avatar-bg text-[12px] font-bold text-lime">
          {a ? initials(a.displayName, a.email) : ''}
        </span>
        <span className="hidden max-w-36 truncate text-[15px] font-semibold uppercase sm:inline">{label}</span>
        <ChevronDown size={16} aria-hidden className="text-muted" />
      </button>
      {open && (
        <div role="menu" className="absolute right-0 top-11 z-30 w-60 rounded-note border border-line bg-panel p-1 shadow-xl">
          {a && (
            <div className="border-b border-line px-3 py-2">
              <div className="truncate font-semibold">{a.displayName ?? 'No name yet'}</div>
              <div className="truncate text-[13px] text-muted">{a.email}</div>
            </div>
          )}
          <Link role="menuitem" to="/plans" onClick={() => setOpen(false)} className="flex items-center gap-2 rounded-control px-3 py-2 text-fg no-underline hover:bg-raised md:hidden">
            <LayoutList size={16} aria-hidden /> My plans
          </Link>
          <Link role="menuitem" to="/help" onClick={() => setOpen(false)} className="flex items-center gap-2 rounded-control px-3 py-2 text-fg no-underline hover:bg-raised md:hidden">
            <LifeBuoy size={16} aria-hidden /> Help
          </Link>
          {runsAField && (
            <Link role="menuitem" to="/fields" onClick={() => setOpen(false)} className="flex items-center gap-2 rounded-control px-3 py-2 text-fg no-underline hover:bg-raised">
              <MapPin size={16} aria-hidden /> Your fields
            </Link>
          )}
          <Link role="menuitem" to="/settings/account" onClick={() => setOpen(false)} className="flex items-center gap-2 rounded-control px-3 py-2 text-fg no-underline hover:bg-raised">
            <Settings size={16} aria-hidden /> Account settings
          </Link>
          <button role="menuitem" type="button" onClick={signOut} className="flex w-full items-center gap-2 rounded-control px-3 py-2 text-left text-fg hover:bg-raised">
            <LogOut size={16} aria-hidden /> Sign out of BLUFOR
          </button>
        </div>
      )}
    </div>
  )
}

const navClass = ({ isActive }: { isActive: boolean }) =>
  cn(
    'relative flex h-14 items-center px-1 text-[15.5px] no-underline',
    isActive ? 'font-semibold text-fg after:absolute after:inset-x-0 after:bottom-0 after:h-[3px] after:rounded-full after:bg-button' : 'text-muted hover:text-fg',
  )

/** The header for signed-in pages (DS2): brand, product switcher, My plans · Help, bell, account. */
export function SignedInHeader() {
  return (
    <header data-print-hide className="sticky top-0 z-20 border-b border-line bg-bg/95 backdrop-blur">
      <div className="flex h-14 items-center gap-4 px-4 md:gap-6 md:px-6">
        <Brand />
        <ProductSwitcher />
        <nav aria-label="Planning" className="ml-2 hidden items-center gap-7 md:flex">
          <NavLink to="/plans" className={navClass}>
            My plans
          </NavLink>
          <NavLink to="/help" className={navClass}>
            Help
          </NavLink>
        </nav>
        <div className="ml-auto flex items-center gap-2">
          <span className="hidden h-9 w-9 items-center justify-center text-muted sm:flex" title="No notifications">
            <Bell size={18} aria-label="Notifications" />
          </span>
          <UserMenu />
        </div>
      </div>
    </header>
  )
}

/** The header for signed-out pages (A01): brand, switcher, Sign in, Create account (one form for both). */
export function SignedOutHeader() {
  const location = useLocation()
  const onSignIn = location.pathname.startsWith('/sign-in')
  return (
    <header className="border-b border-line bg-bg">
      <div className="flex h-14 items-center gap-4 px-4 md:px-6">
        <a href="/plan/sign-in" className="flex items-center gap-2.5 text-fg no-underline">
          <BluforMark size={24} />
          <span className="text-[17px] font-bold tracking-tight">BLUFOR</span>
        </a>
        <ProductSwitcher />
        <div className="ml-auto flex items-center gap-3 md:gap-6">
          <Link to="/sign-in" className={cn('text-[15.5px] font-semibold no-underline', onSignIn ? 'text-link md:text-fg' : 'text-link')}>
            Sign in
          </Link>
          <Link
            to="/sign-in?new=1"
            className="hidden h-9 items-center rounded-control bg-button px-6 text-[15px] font-semibold text-white no-underline hover:bg-button-hover md:inline-flex"
          >
            Create account
          </Link>
        </div>
      </div>
    </header>
  )
}

/** Layout for signed-in pages: header, offline banner (X01), the page. Signed-out visitors go to sign-in. */
export function AppShell() {
  const session = useSession()
  const location = useLocation()
  const navigate = useNavigate()

  useEffect(() => {
    if (!session) {
      // A remembered email means a session ended under the person (A04 "Session ended"); a first
      // visit or an explicit sign-out just shows the form.
      const next = encodeURIComponent(location.pathname + location.search)
      const notice = lastEmail() ? 'notice=expired&' : ''
      navigate(`/sign-in?${notice}next=${next}`, { replace: true })
    }
  }, [session, location.pathname, location.search, navigate])

  if (!session) return null
  return (
    <div className="min-h-screen bg-bg">
      <SignedInHeader />
      <OfflineBanner />
      <Outlet />
    </div>
  )
}

export function SignedOutShell({ children }: { children: ReactNode }) {
  return (
    <div className="min-h-screen bg-bg">
      <SignedOutHeader />
      <OfflineBanner />
      {children}
    </div>
  )
}
