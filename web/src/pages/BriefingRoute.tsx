import { usePlan } from '@/hooks/usePlan'
import { BriefingEditorPage } from './BriefingEditorPage'
import { BriefingPage } from './BriefingPage'

/**
 * The sidebar's one "Briefing" link: staff land in the editor (B01), everyone else in the reader
 * (B02/B03). The overview already told us the role, so nothing flashes the wrong page first. The
 * editor's own API calls still refuse a non-staff caller; this only chooses which page to draw.
 */
export function BriefingRoute() {
  const plan = usePlan()
  return plan.myRole === 'owner' || plan.myRole === 'coLeader' ? <BriefingEditorPage /> : <BriefingPage />
}
