import { createContext, useContext } from 'react'
import type { OverviewView } from '@/lib/api'

/**
 * The loaded overview for the open plan, shared by the workspace shell (#1009). The sidebar's numbers
 * and the Overview page read the same object, so a plan page makes one overview request.
 */
export const PlanContext = createContext<OverviewView | null>(null)

/** The loaded overview for the open plan. Only valid inside a PlanWorkspace. */
export function usePlan(): OverviewView {
  const v = useContext(PlanContext)
  if (!v) throw new Error('usePlan() used outside a PlanWorkspace')
  return v
}
