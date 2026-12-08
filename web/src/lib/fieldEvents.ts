import type { FieldEvent, FieldEventSource, FieldView } from '@/lib/api'

const WEEKDAY: Intl.DateTimeFormatOptions = { weekday: 'short', month: 'short', day: 'numeric', timeZone: 'UTC' }

/**
 * One line under an event on K00: "Sat Jan 16 · sign-up open · 96 of 120", or for a past one
 * "Sat Jan 17, 2026 · 104 players · ended". A past event carries its year, because the list runs
 * back over several years; this year's does not need it.
 */
export function eventLine(e: FieldEvent): string {
  const parts: string[] = []
  if (e.startsOn) {
    const d = new Date(`${e.startsOn}T00:00:00Z`)
    const day = d.toLocaleDateString('en-US', WEEKDAY).replace(',', '')
    parts.push(e.status === 'ended' ? `${day}, ${d.getUTCFullYear()}` : day)
  }
  const count = e.cap != null && e.status !== 'ended' ? `${e.players} of ${e.cap}` : `${e.players} ${e.players === 1 ? 'player' : 'players'}`
  switch (e.status) {
    case 'signUpOpen': parts.push('sign-up open', count); break
    case 'inTracking': parts.push(count, 'in Tracking'); break
    case 'ended': parts.push(count, 'ended'); break
    default: parts.push('draft')
  }
  return parts.join(' · ')
}

/** The waiver as K00 writes it: the address without the scheme. */
export function waiverLabel(url: string): string {
  return url.replace(/^https?:\/\//, '').replace(/\/$/, '')
}

/* ── K01, "Copy last year's event" (#1088) ─────────────────────────────────────────────────── */

const LONG_DAY: Intl.DateTimeFormatOptions = { weekday: 'short', month: 'short', day: 'numeric', year: 'numeric', timeZone: 'UTC' }

/** "Sat, Jan 17, 2026" for a yyyy-mm-dd date. UTC on purpose: a date has no zone. */
export function longDay(iso: string): string {
  return new Date(`${iso}T00:00:00Z`).toLocaleDateString('en-US', LONG_DAY)
}

/** A line in K01's list: "Cedar Hill Winter Op · Sat Jan 17, 2026 · 104 players". */
export function sourceLabel(s: FieldEventSource): string {
  return `${s.name} · ${longDay(s.startsOn).replace(',', '')} · ${s.players} ${s.players === 1 ? 'player' : 'players'}`
}

/**
 * The same weekday about a year on: 52 weeks later. A field's annual event is "the third Saturday of
 * January", not "January 17", so Sat Jan 17, 2026 becomes Sat Jan 16, 2027 (board K01).
 */
export function sameWeekdayNextYear(iso: string): string {
  const d = new Date(`${iso}T00:00:00Z`)
  d.setUTCDate(d.getUTCDate() + 364)
  return d.toISOString().slice(0, 10)
}

/** "10:00 – 15:00" from "10:00:00" times, or null when there are none. */
export function hoursLine(start: string | null, end: string | null): string | null {
  if (!start) return null
  return end ? `${start.slice(0, 5)} – ${end.slice(0, 5)}` : start.slice(0, 5)
}

const QUESTION_LABEL: Record<string, string> = {
  name: 'name', callsign: 'callsign', team: 'team', playWith: 'play-with', emergencyContact: 'emergency contact',
}

/** K01's "Kept" rows, said in the organizer's words. Each row says only what this copy really brings. */
export function keptRows(s: FieldEventSource, f: Pick<FieldView, 'map' | 'fpsLimits' | 'eyeProtection' | 'waiverUrl'>): { label: string; detail: string }[] {
  const rules = [f.map ? 'AO' : null, f.fpsLimits ? 'FPS limits' : null, f.eyeProtection ? 'eye protection' : null, f.waiverUrl ? 'waiver link' : null]
    .filter(Boolean).join(', ')
  const names = s.sides.map((x) => x.name)
  const sides = names.length === 2 ? `${names[0]} and ${names[1]}` : names.join(', ')
  const caps = s.sides.map((x) => x.cap)
  const places = caps.every((c) => c != null && c === caps[0]) ? `${caps[0]} places each` : null
  return [
    { label: 'Field map and rules', detail: rules ? `from the field page: ${rules}` : 'from the field page' },
    { label: s.sides.length === 2 ? 'Two sides' : `${s.sides.length} sides`, detail: [sides, places, 'you assign or auto-balance'].filter(Boolean).join(', ') },
    { label: 'One-page briefing', detail: "last year's text; dates updated for you" },
    { label: 'Sign-up questions', detail: s.questions.map((q) => QUESTION_LABEL[q] ?? q).join(', ') },
  ]
}

/**
 * This year's name: "Winter Op 2026" becomes "Winter Op 2027", and a name with no year gets one, so
 * the field page never lists two events with one name. The server's FieldEventService.NextName
 * does the same when no name is sent.
 */
export function nextName(name: string, oldYear: string, newYear: string): string {
  if (!newYear) return name
  const year = new RegExp(`\\b${oldYear}\\b`)
  return year.test(name) ? name.replace(year, newYear) : `${name} ${newYear}`
}
