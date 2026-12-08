import type { FieldEvent } from '@/lib/api'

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
