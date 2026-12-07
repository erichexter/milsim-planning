import { Navigate } from 'react-router'
import { usePlan } from '@/hooks/usePlan'
import { OverviewPage } from './OverviewPage'

/**
 * The plan's index route (#1245). The overview is the staff's page, and the API refuses it to a plain
 * player. A player who opens `/plans/:id` (the group text from CM1 links there) lands on their own
 * home instead of a page that cannot load. The shell already knows the role, so nothing flashes first.
 */
export function OverviewRoute() {
  const plan = usePlan()
  if (plan.myRole === 'player') return <Navigate to="home" replace />
  return <OverviewPage />
}
