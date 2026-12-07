import { NavLink } from 'react-router'
import { cn } from '@/lib/utils'

/**
 * The tabs under "Faction settings" (board S03 and S04). Only the tabs that exist are drawn: the board also
 * has General and Visibility, and a tab that opened nothing would be worse than a missing one.
 */
export function SettingsTabs({ planId }: { planId: string }) {
  const tab = ({ isActive }: { isActive: boolean }) =>
    cn(
      '-mb-px border-b-2 px-1 pb-3 text-[14.5px] no-underline',
      isActive ? 'border-link font-semibold text-fg' : 'border-transparent text-muted hover:text-fg',
    )
  return (
    <nav aria-label="Faction settings" className="flex gap-7 border-b border-line">
      <NavLink to={`/plans/${planId}/settings`} end className={tab}>Staff</NavLink>
      <NavLink to={`/plans/${planId}/settings/danger`} className={tab}>Danger zone</NavLink>
    </nav>
  )
}
