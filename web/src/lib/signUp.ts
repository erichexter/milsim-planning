import { hoursLine, longDay } from './fieldEvents'

/* ── K03, the sign-up page (#1090) ────────────────────────────────────────────────────────────── */

export interface SignUpSide { name: string; color: string | null; cap: number | null; taken: number }
export interface SignUpPageView {
  eventId: string
  name: string
  fieldName: string | null
  location: string | null
  startsOn: string
  startsAtTime: string | null
  endsAtTime: string | null
  timeZone: string | null
  isOpen: boolean
  closesOn: string
  sides: SignUpSide[]
  eyeProtection: string | null
  fpsLimits: string | null
  waiverUrl: string | null
  organizer: string | null
  questions: string[]
}
export interface MySignUp { status: 'none' | 'signedUp'; planId: string | null; callsign: string | null }
export interface SignUpDetails { name: string; callsign: string; team: string; playWith: string; emergencyContact: string }
export interface SignUpDone { planId: string; alreadyOnTheList: boolean }

/** The page's own path. The organizer copies it from K02; last year's players get it by email. */
export const signUpPath = (eventId: string) => `/events/${eventId}/sign-up`

/** "Sat, Jan 16, 2027 · 10:00 – 15:00 · Cedar Hill Airsoft, Bastrop, TX", as K03's hero writes it. */
export function heroLine(v: Pick<SignUpPageView, 'startsOn' | 'startsAtTime' | 'endsAtTime' | 'fieldName' | 'location'>): string {
  const where = [v.fieldName, v.location].filter(Boolean).join(', ')
  return [longDay(v.startsOn), hoursLine(v.startsAtTime, v.endsAtTime), where].filter(Boolean).join(' · ')
}

/** K03's chip: "Sign-up open until Jan 15", or "Sign-up closed". */
export function openLine(v: Pick<SignUpPageView, 'isOpen' | 'closesOn'>): string {
  if (!v.isOpen) return 'Sign-up closed'
  const d = new Date(`${v.closesOn}T00:00:00Z`).toLocaleDateString('en-US', { month: 'short', day: 'numeric', timeZone: 'UTC' })
  return `Sign-up open until ${d}`
}

/** One side's card: "48 of 60 taken" and "12 places left". With no cap, only the count. */
export function placesLines(s: SignUpSide): { taken: string; left: string | null; percent: number } {
  if (s.cap == null) return { taken: `${s.taken} signed up`, left: null, percent: 0 }
  const left = Math.max(0, s.cap - s.taken)
  return {
    taken: `${s.taken} of ${s.cap} taken`,
    left: left === 0 ? 'Full' : `${left} ${left === 1 ? 'place' : 'places'} left`,
    percent: Math.min(100, Math.round((s.taken / Math.max(1, s.cap)) * 100)),
  }
}

/** True when every side has a cap and no place is left: the form is replaced by a note. */
export const isFull = (sides: SignUpSide[]) => sides.length > 0 && sides.every((s) => s.cap != null && s.taken >= s.cap)

/** The body the API takes: trimmed, and only the questions the organizer asks. */
export function signUpBody(d: SignUpDetails, questions: string[]): Partial<SignUpDetails> {
  const asks = (k: string) => questions.includes(k)
  return {
    name: d.name.trim(),
    ...(asks('callsign') ? { callsign: d.callsign.trim() } : {}),
    ...(asks('team') ? { team: d.team.trim() } : {}),
    ...(asks('playWith') ? { playWith: d.playWith.trim() } : {}),
    ...(asks('emergencyContact') ? { emergencyContact: d.emergencyContact.trim() } : {}),
  }
}

/*
 * THE DETAILS WAIT IN THIS TAB WHILE THE PLAYER CONFIRMS THEIR EMAIL. A new account must confirm before it can sign
 * up (Q18), and the code page is a different page. Without this the player types their name, callsign and
 * emergency contact, confirms, and then has to type them all again. Session storage, so the details leave with the
 * tab and never reach another device or another person on a shared computer.
 */
const KEY = (eventId: string) => `blufor.signUp.${eventId}`

export function keepDetails(eventId: string, body: Partial<SignUpDetails>, store: Storage = sessionStorage): void {
  store.setItem(KEY(eventId), JSON.stringify(body))
}

/** The kept details, once: they are removed as they are read, so a second sign-up never reuses them. */
export function takeDetails(eventId: string, store: Storage = sessionStorage): Partial<SignUpDetails> | null {
  const raw = store.getItem(KEY(eventId))
  store.removeItem(KEY(eventId))
  if (!raw) return null
  try {
    const v = JSON.parse(raw) as unknown
    return v && typeof v === 'object' ? (v as Partial<SignUpDetails>) : null
  } catch {
    return null
  }
}

/** An event id from a query string, or null. Only a GUID passes, so the value is safe in an API path. */
export function eventIdParam(v: string | null): string | null {
  return v && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(v) ? v : null
}
