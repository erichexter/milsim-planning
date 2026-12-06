import type { TimeZoneGuess } from '@/lib/timezone'

/**
 * The event facts from C01, step 1 of "Plan my side" (#993).
 *
 * Step 1 cannot create the plan on its own: the API requires a side name, and that is step 2's
 * question (#994). So step 1 keeps its answers here and step 2 sends both together. The draft also
 * survives a closed tab, which is what X01 promises.
 */
export interface PlanDraft {
  eventName: string
  startsOn: string
  startsAtTime: string
  endsOn: string
  endsAtTime: string
  gateOpensAtTime: string
  timeZone: string
  fieldName: string
  eventSiteUrl: string
}

export const EMPTY_DRAFT: PlanDraft = {
  eventName: '',
  startsOn: '',
  startsAtTime: '',
  endsOn: '',
  endsAtTime: '',
  gateOpensAtTime: '',
  timeZone: '',
  fieldName: '',
  eventSiteUrl: '',
}

export const PLAN_DRAFT_KEY = 'plan-new'

/** Tracking caps a location at 200 characters, so a longer one would be cut on the send. */
export const FIELD_MAX = 200
export const EVENT_NAME_MAX = 200
export const EVENT_SITE_MAX = 500

export type DraftErrors = Partial<Record<keyof PlanDraft, string>>

/**
 * What C01 refuses, and why. The server checks all of this again; this exists so the leader is
 * told before they press Next, not after a round trip.
 */
export function validateDraft(d: PlanDraft): DraftErrors {
  const e: DraftErrors = {}

  if (!d.eventName.trim()) e.eventName = 'Give the event a name.'
  else if (d.eventName.trim().length > EVENT_NAME_MAX) e.eventName = `At most ${EVENT_NAME_MAX} characters.`

  if (!d.startsOn) e.startsOn = 'Say when the game starts.'
  if (!d.fieldName.trim()) e.fieldName = 'Say where the game is.'
  else if (d.fieldName.trim().length > FIELD_MAX) e.fieldName = `At most ${FIELD_MAX} characters.`

  /* END AFTER START, comparing the time when the days match. A one-day game that ends before it
   * starts is what a date-only check lets through, and most games are one day. */
  if (d.startsOn && d.endsOn) {
    if (d.endsOn < d.startsOn) e.endsOn = 'The end is before the start.'
    else if (d.endsOn === d.startsOn && d.startsAtTime && d.endsAtTime && d.endsAtTime <= d.startsAtTime)
      e.endsAtTime = 'The end is before the start.'
  }

  if (d.eventSiteUrl.trim()) {
    const url = d.eventSiteUrl.trim()
    const withScheme = /^https?:\/\//i.test(url) ? url : `https://${url}`
    try {
      const parsed = new URL(withScheme)
      if (!parsed.hostname.includes('.')) throw new Error('no dot')
      if (url.length > EVENT_SITE_MAX) e.eventSiteUrl = `At most ${EVENT_SITE_MAX} characters.`
    } catch {
      e.eventSiteUrl = 'That is not a web address.'
    }
  }

  return e
}

/** The address as the API wants it: a scheme is added when the leader typed none. */
export function normalizeSiteUrl(raw: string): string | null {
  const url = raw.trim()
  if (!url) return null
  return /^https?:\/\//i.test(url) ? url : `https://${url}`
}

/** A time as the API wants it, or null. The inputs give "HH:MM"; the API takes "HH:MM:SS". */
export function apiTime(value: string): string | null {
  if (!value) return null
  return value.length === 5 ? `${value}:00` : value
}

export type { TimeZoneGuess }
