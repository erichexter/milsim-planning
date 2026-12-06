import { clsx, type ClassValue } from 'clsx'
import { twMerge } from 'tailwind-merge'

export function cn(...inputs: ClassValue[]) {
  return twMerge(clsx(inputs))
}

/**
 * Where to go after sign-in. Only a path inside Planning is accepted: "/plans", never "//evil.example"
 * or "https://…", so a crafted sign-in link cannot bounce a fresh session to another site.
 */
export function safeNext(next: string | null | undefined, fallback = '/plans'): string {
  if (!next) return fallback
  if (!next.startsWith('/') || next.startsWith('//') || next.startsWith('/\\')) return fallback
  if ([...next].some((c) => c.charCodeAt(0) < 0x20)) return fallback
  return next
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']

/** "Dec 12–13, 2026", "Dec 31, 2026 – Jan 1, 2027", or "Dates not set". Dates are plain calendar days. */
export function formatDates(start: string | null, end: string | null): string {
  if (!start) return 'Dates not set'
  const [sy, sm, sd] = start.split('-').map(Number)
  if (!end || end === start) return `${MONTHS[sm - 1]} ${sd}, ${sy}`
  const [ey, em, ed] = end.split('-').map(Number)
  if (sy === ey && sm === em) return `${MONTHS[sm - 1]} ${sd}–${ed}, ${sy}`
  if (sy === ey) return `${MONTHS[sm - 1]} ${sd} – ${MONTHS[em - 1]} ${ed}, ${sy}`
  return `${MONTHS[sm - 1]} ${sd}, ${sy} – ${MONTHS[em - 1]} ${ed}, ${ey}`
}

/** "Chris Tan" → "CT"; "ctan@example.com" → "CT". */
export function initials(name: string | null | undefined, email: string): string {
  const source = (name ?? '').trim() || email.split('@')[0]
  const parts = source.split(/[\s._-]+/).filter(Boolean)
  const letters = parts.length >= 2 ? parts[0][0] + parts[1][0] : source.slice(0, 2)
  return letters.toUpperCase()
}

export function monthYear(iso: string): string {
  const d = new Date(iso)
  return `${MONTHS[d.getUTCMonth()]} ${d.getUTCFullYear()}`
}
