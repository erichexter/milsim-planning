import { NavLink } from 'react-router'
import { CreditCard, KeyRound, User } from 'lucide-react'
import { cn } from '@/lib/utils'

/* The Settings sidebar (S01, S02). Only the sections that exist are listed: the board also draws
 * "Email and notifications" and "Connected apps", and a link to a page that is not built yet would
 * be a dead end for the one person who clicks it. */
const SECTIONS = [
  { to: '/settings/account', label: 'Account', Icon: User },
  { to: '/settings/billing', label: 'Plan and billing', Icon: CreditCard },
  { to: '/settings/tokens', label: 'API tokens', Icon: KeyRound },
]

export function SettingsNav() {
  return (
    <aside className="border-line px-4 pt-4 md:min-h-[calc(100vh-56px)] md:w-[260px] md:shrink-0 md:border-r md:px-3 md:py-8">
      <h2 className="mx-3 mb-4 mt-0 hidden text-[22px] font-bold md:block">Settings</h2>
      <nav aria-label="Settings" className="flex gap-2 md:flex-col">
        {SECTIONS.map(({ to, label, Icon }) => (
          <NavLink
            key={to}
            to={to}
            className={({ isActive }) =>
              cn('flex items-center gap-3 rounded-[10px] px-3 py-2.5 text-[15px] no-underline', isActive ? 'border border-line bg-raised font-semibold text-fg' : 'text-muted hover:text-fg')
            }
          >
            <Icon size={18} aria-hidden /> {label}
          </NavLink>
        ))}
      </nav>
      <p className="mx-3 mt-6 hidden text-[13px] text-muted md:block">Shared with BLUFOR Tracking</p>
    </aside>
  )
}
