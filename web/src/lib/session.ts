/**
 * The shared BLUFOR session (BUILD-PLAN 3.1). Self-contained on purpose: the same file is meant to live in
 * both web apps (Planning at /plan and Tracking web at /airsoft), which share one origin and therefore one
 * localStorage.
 *
 *   fc_token    the Tracking access token (bearer, 1 hour). Tracking web already reads and writes this key.
 *   fc_refresh  the Tracking refresh token (14 days, rotating, 120 s reuse grace).
 *   fc_expires  when fc_token expires, epoch milliseconds.
 *
 * Rules:
 *   - No fc_token means signed out, whatever else is stored. A leftover fc_refresh is wiped instead of used:
 *     today's Tracking web signs out by removing only fc_token, and that must not be undone here.
 *   - Refresh happens about 12 minutes before expiry (80% of the 1-hour lifetime), or once after a 401.
 *     navigator.locks makes only one tab refresh; the others read the new token from storage.
 *   - Signing out clears all three keys, which signs the person out of both products.
 *   - Nothing here touches cookies.
 */

export const KEYS = { token: 'fc_token', refresh: 'fc_refresh', expires: 'fc_expires' } as const
const LAST_EMAIL = 'blufor_last_email'
const LOCK = 'blufor-session-refresh'
const REFRESH_LEAD_MS = 12 * 60 * 1000

/**
 * Where Tracking's auth routes live. Planning reaches them at /airsoft-api; Tracking web talks to its own
 * API base. Set once at start-up so this file can stay byte-identical in both apps rather than forking.
 */
let trackingApi = '/airsoft-api'

export function setApiBase(base: string): void {
  trackingApi = base.replace(/\/$/, '')
}

export interface Session {
  token: string
  refresh: string | null
  expiresAt: number | null
}

/** The token answer from Tracking's /auth/enter, /auth/login and /auth/refresh. */
export interface TokenAnswer {
  accessToken: string
  refreshToken?: string | null
  expiresIn?: number | null
}

export class SessionExpiredError extends Error {
  constructor() {
    super('Your session expired. Sign in again.')
    this.name = 'SessionExpiredError'
  }
}

type Listener = () => void
const listeners = new Set<Listener>()
let cached: { raw: string; value: Session | null } | null = null

function store(): Storage | null {
  // globalThis first: in a browser this IS window.localStorage, and under a plain Node test runner a
  // fake can be assigned to it, so the module needs no DOM to be tested. Private mode and blocked site
  // data make the accessor itself throw, so it stays inside try/catch.
  try {
    const g = (globalThis as { localStorage?: Storage }).localStorage
    if (g) return g
  } catch {
    /* fall through */
  }
  try {
    return window.localStorage
  } catch {
    return null
  }
}

/** The current session, or null when signed out. Stable object identity while storage is unchanged. */
export function readSession(): Session | null {
  const s = store()
  if (!s) return null
  const token = s.getItem(KEYS.token)
  const refresh = s.getItem(KEYS.refresh)
  const expires = s.getItem(KEYS.expires)
  const raw = `${token}|${refresh}|${expires}`
  if (cached && cached.raw === raw) return cached.value

  let value: Session | null
  if (!token) {
    if (refresh || expires) {
      // Signed out elsewhere (Tracking web removes only fc_token): never resurrect the session.
      s.removeItem(KEYS.refresh)
      s.removeItem(KEYS.expires)
    }
    value = null
  } else {
    const n = expires ? Number(expires) : NaN
    value = { token, refresh: refresh || null, expiresAt: Number.isFinite(n) ? n : null }
  }
  cached = { raw: `${s.getItem(KEYS.token)}|${s.getItem(KEYS.refresh)}|${s.getItem(KEYS.expires)}`, value }
  return value
}

export function saveTokens(answer: TokenAnswer, email?: string): Session {
  const s = store()
  if (!s) throw new Error('This browser does not allow storage, so BLUFOR cannot keep you signed in.')
  s.setItem(KEYS.token, answer.accessToken)
  if (answer.refreshToken) s.setItem(KEYS.refresh, answer.refreshToken)
  else s.removeItem(KEYS.refresh)
  if (answer.expiresIn && answer.expiresIn > 0) s.setItem(KEYS.expires, String(Date.now() + answer.expiresIn * 1000))
  else s.removeItem(KEYS.expires)
  if (email) s.setItem(LAST_EMAIL, email)
  notify()
  return readSession()!
}

/** Signs out of both products. `keepEmail` keeps the address for the "Session ended" form (A04). */
export function clearSession(keepEmail = false): void {
  const s = store()
  if (s) {
    s.removeItem(KEYS.token)
    s.removeItem(KEYS.refresh)
    s.removeItem(KEYS.expires)
    if (!keepEmail) s.removeItem(LAST_EMAIL)
  }
  notify()
}

export function lastEmail(): string {
  return store()?.getItem(LAST_EMAIL) ?? ''
}

export function subscribe(listener: Listener): () => void {
  listeners.add(listener)
  return () => listeners.delete(listener)
}

function notify() {
  listeners.forEach((l) => l())
}

/** Should this session be refreshed now? */
export function needsRefresh(session: Session, now = Date.now()): boolean {
  return session.refresh !== null && session.expiresAt !== null && session.expiresAt - now <= REFRESH_LEAD_MS
}

async function withLock<T>(work: () => Promise<T>): Promise<T> {
  const locks = (navigator as Navigator & { locks?: LockManager }).locks
  if (locks?.request) return locks.request(LOCK, work) as Promise<T>
  return work()
}

/**
 * Refreshes the access token through Tracking's POST /auth/refresh. Returns the new session, or null
 * when the refresh token is gone or refused (the session is then cleared, keeping the email for A04).
 * A network failure throws and keeps the session: being offline is not being signed out.
 *
 * `seenToken` is the token the caller had; if another tab already replaced it, that token is used.
 */
export async function refreshSession(seenToken?: string): Promise<Session | null> {
  return withLock(async () => {
    const current = readSession()
    if (!current) return null
    if (seenToken && current.token !== seenToken) return current
    if (seenToken === undefined && !needsRefresh(current)) return current
    if (!current.refresh) {
      clearSession(true)
      return null
    }
    const res = await fetch(`${trackingApi}/auth/refresh`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ refreshToken: current.refresh }),
      credentials: 'omit',
      // A hung request on a captive portal or a satellite field link would otherwise hold the cross-tab
      // lock open and stall every tab's refresh, in both apps.
      signal: AbortSignal.timeout(15_000),
    })
    if (res.status === 401 || res.status === 400 || res.status === 403) {
      clearSession(true)
      return null
    }
    if (!res.ok) throw new Error(`Refresh failed (${res.status})`)
    const answer = (await res.json()) as TokenAnswer
    if (!answer?.accessToken) throw new Error('Refresh answer had no token')

    // Re-read storage before writing. The session can have changed while the request was in flight, and
    // clearSession does not take this lock: if the person signed out in ANY tab of EITHER app during
    // those few seconds, writing the answer would hand them back a 14-day session on a shared laptop --
    // undoing the very thing the shared sign-out exists for. Dropping the answer is safe: the next call
    // that needs a token will refresh again.
    const after = readSession()
    if (!after) return null
    if (after.refresh !== current.refresh) return after

    return saveTokens(answer)
  })
}

/**
 * Keeps the session fresh while the app is open: a timer for the next refresh, and the `storage` event
 * so a sign-in, refresh or sign-out in another tab (or in Tracking web) shows up here at once.
 */
export function startSessionKeeper(): () => void {
  let timer: ReturnType<typeof setTimeout> | undefined

  const schedule = () => {
    if (timer) clearTimeout(timer)
    const s = readSession()
    if (!s || s.expiresAt === null || s.refresh === null) return
    const wait = Math.max(0, s.expiresAt - REFRESH_LEAD_MS - Date.now())
    timer = setTimeout(() => {
      refreshSession().catch(() => {
        // Offline or Tracking restarting: try again in a minute.
        timer = setTimeout(schedule, 60_000)
      })
    }, wait)
  }

  const onStorage = (e: StorageEvent) => {
    if (e.key === null || (Object.values(KEYS) as string[]).includes(e.key)) {
      cached = null
      notify()
    }
  }

  const target = (globalThis as { addEventListener?: typeof window.addEventListener }).addEventListener
    ? (globalThis as unknown as Window)
    : undefined
  target?.addEventListener('storage', onStorage)
  const unsubscribe = subscribe(schedule)
  schedule()
  return () => {
    if (timer) clearTimeout(timer)
    target?.removeEventListener('storage', onStorage)
    unsubscribe()
  }
}
