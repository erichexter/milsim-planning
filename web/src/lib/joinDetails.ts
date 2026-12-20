/*
 * P01 → P02b (#1382). THE JOIN DETAILS WAIT IN THIS TAB WHILE THE PLAYER CONFIRMS THEIR EMAIL.
 *
 * A new account must confirm its email before it can join (#990), and the code page is a different page.
 * Without this, the confirm page finished the join with `{}`, and the roster row got the email as the name
 * and no callsign. Session storage, as for K03's sign-up (lib/signUp.ts): the details leave with the tab and
 * never reach another device or another person on a shared computer. Keyed by the link's slug, so a second
 * link in the same tab never gets the first one's details.
 */
export interface JoinDetails { name: string; callsign: string; team: string }

const KEY = (slug: string) => `blufor.join.${slug}`

/** Keep the details for the confirm page. Storage can be blocked (some in-app browsers): then nothing is kept. */
export function keepJoinDetails(slug: string, details: JoinDetails, store?: Storage): void {
  try {
    ;(store ?? sessionStorage).setItem(KEY(slug), JSON.stringify(details))
  } catch {
    /* Blocked storage. The confirm page then joins without them, as before. */
  }
}

/** The kept details, once: they are removed as they are read, so a second join never reuses them. */
export function takeJoinDetails(slug: string, store?: Storage): JoinDetails | null {
  try {
    const s = store ?? sessionStorage
    const raw = s.getItem(KEY(slug))
    s.removeItem(KEY(slug))
    if (!raw) return null
    const v = JSON.parse(raw) as unknown
    if (!v || typeof v !== 'object') return null
    const o = v as Record<string, unknown>
    const text = (x: unknown) => (typeof x === 'string' ? x : '')
    return { name: text(o.name), callsign: text(o.callsign), team: text(o.team) }
  } catch {
    return null
  }
}
