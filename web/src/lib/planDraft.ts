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
  /** Set when the plan is started from a field page (K00, #1087). The API checks the caller is on its staff. */
  fieldId?: string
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

/** C02's answers (#994). Kept beside the event ones until step 2 sends both. */
export interface SideDraft {
  sideName: string
  shortName: string
  sideColor: string
  cap: string
  coLeaderEmails: string
  opforName: string
  opforColor: string
  opforSize: string
  inviteOpforLeader: boolean
  opforLeaderEmail: string
}

export const EMPTY_SIDE: SideDraft = {
  sideName: '',
  shortName: '',
  sideColor: '#2EC4B6',
  cap: '',
  coLeaderEmails: '',
  opforName: 'OPFOR',
  opforColor: '#E0A040',
  opforSize: '',
  inviteOpforLeader: false,
  opforLeaderEmail: '',
}

export const SIDE_NAME_MAX = 120
export const SHORT_NAME_MAX = 32

export type SideErrors = Partial<Record<keyof SideDraft, string>>

/**
 * What C02 refuses.
 *
 * NOTHING ABOUT OPFOR BLOCKS. The board marks that whole card optional, and the leader must be
 * able to finish their own plan without knowing anything about the other side.
 */
export function validateSide(d: SideDraft): SideErrors {
  const e: SideErrors = {}

  if (!d.sideName.trim()) e.sideName = 'Name your side.'
  else if (d.sideName.trim().length > SIDE_NAME_MAX) e.sideName = `At most ${SIDE_NAME_MAX} characters.`

  if (d.shortName.trim().length > SHORT_NAME_MAX) e.shortName = `At most ${SHORT_NAME_MAX} characters.`

  if (d.cap.trim()) {
    const n = Number(d.cap)
    if (!Number.isInteger(n) || n < 1 || n > 5000) e.cap = 'A cap is between 1 and 5,000 players.'
  }

  /* The OPFOR size is checked only for being a number. C02 calls it "For your briefing only", so a
   * leader guessing badly must not be stopped. */
  if (d.opforSize.trim()) {
    const n = Number(d.opforSize)
    if (!Number.isInteger(n) || n < 0 || n > 100000) e.opforSize = 'That is not a real number of players.'
  }

  for (const address of splitEmails(d.coLeaderEmails)) {
    if (!looksLikeEmail(address)) {
      e.coLeaderEmails = `${address} does not look like an email address.`
      break
    }
  }

  /* An address typed here NEVER blocks Next. The board says ticking only shows the field, and the
   * leader finishes their plan either way, so a bad one is simply not sent. */
  return e
}

/** Addresses typed as a list: commas, semicolons, spaces or new lines all separate. */
export function splitEmails(raw: string): string[] {
  return raw.split(/[,;\s]+/).map((s) => s.trim()).filter(Boolean)
}

export function looksLikeEmail(value: string): boolean {
  return /^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(value.trim())
}

export const PLAN_DRAFT_KEY = 'plan-new'
export const SIDE_DRAFT_KEY = 'plan-new-side'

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
