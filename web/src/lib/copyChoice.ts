/** What C06 chose (#1039), kept with the step 1 draft until step 2 makes the plan and the copy runs. */
export interface CopyChoice {
  sourcePlanId: string
  label: string
  shortName: string
  units: boolean
  briefing: boolean
  radioNets: boolean
}

export const COPY_DRAFT_KEY = 'plan-new-copy'

export function readCopyChoice(raw: string | null): CopyChoice | null {
  if (!raw) return null
  try {
    const c = JSON.parse(raw) as CopyChoice
    return c.sourcePlanId ? c : null
  } catch {
    return null
  }
}

/** "platoons and squads, radio nets". */
export const describeCopy = (c: CopyChoice) =>
  [c.units && 'platoons and squads', c.briefing && 'briefing', c.radioNets && 'radio nets'].filter(Boolean).join(', ')
