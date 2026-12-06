import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { KEYS, clearSession, readSession, refreshSession, saveTokens, startSessionKeeper } from '../session'

/* The two halves of #978 that nothing was covering: the timer that keeps a session alive while a tab
 * sits open, and the cross-tab lock that stops every open tab refreshing at once.
 *
 * Both are the kind of code that looks obviously correct and is never executed by a test. The timer
 * had no test at all. The lock had none either, and worse: `withLock` falls back to running the work
 * directly when `navigator.locks` is missing, which it is under happy-dom — so a test written
 * without thinking about that exercises the FALLBACK and reports the lock as working.
 *
 * So these install a lock that genuinely serializes, and there is a control at the bottom showing
 * what happens without one. If the control ever stops failing, the lock has stopped mattering and
 * these tests have stopped meaning anything.
 */

const HOUR = 3_600_000
const LEAD = 12 * 60 * 1000

/** A LockManager that really serializes, so the lock path is the one under test. */
function installLock() {
  const queues = new Map<string, Promise<unknown>>()
  const held: string[] = []
  const locks = {
    request: <T>(name: string, work: () => Promise<T>): Promise<T> => {
      const prior = queues.get(name) ?? Promise.resolve()
      const run = prior.then(async () => {
        held.push(name)
        try {
          return await work()
        } finally {
          held.pop()
        }
      })
      queues.set(
        name,
        run.catch(() => undefined),
      )
      return run as Promise<T>
    },
  }
  Object.defineProperty(navigator, 'locks', { value: locks, configurable: true })
  return () => Reflect.deleteProperty(navigator as object, 'locks')
}

/** One refresh answer per call, so two tabs asking twice would be visible as two tokens. */
function trackingAnswers() {
  let n = 0
  return vi.spyOn(globalThis, 'fetch').mockImplementation(async () => {
    n += 1
    return new Response(
      JSON.stringify({ accessToken: `refreshed-${n}`, refreshToken: `r-${n}`, expiresIn: 3600 }),
      { status: 200, headers: { 'Content-Type': 'application/json' } },
    )
  })
}

let removeLock: (() => void) | undefined

beforeEach(() => {
  localStorage.clear()
  vi.restoreAllMocks()
})

afterEach(() => {
  removeLock?.()
  removeLock = undefined
  vi.useRealTimers()
})

describe('the session keeper, on a clock', () => {
  it('refreshes before the token expires rather than letting it lapse', async () => {
    vi.useFakeTimers()
    removeLock = installLock()
    const fetchSpy = trackingAnswers()

    saveTokens({ accessToken: 'first', refreshToken: 'r0', expiresIn: 3600 })
    const stop = startSessionKeeper()

    // Nothing should happen for the first three quarters of the hour.
    await vi.advanceTimersByTimeAsync(HOUR - LEAD - 1000)
    expect(fetchSpy, 'refreshing early throws away most of the token lifetime').not.toHaveBeenCalled()
    expect(readSession()?.token).toBe('first')

    // Twelve minutes out, it goes.
    await vi.advanceTimersByTimeAsync(2000)
    expect(fetchSpy).toHaveBeenCalledTimes(1)
    expect(readSession()?.token).toBe('refreshed-1')

    stop()
  })

  it('keeps going: the refreshed token schedules the next one', async () => {
    /* The timer is re-armed through the subscription that saveTokens notifies, not by the timer
     * callback itself. That is easy to break and impossible to notice -- a session that refreshes
     * exactly once and then silently expires an hour later looks like a server problem. */
    vi.useFakeTimers()
    removeLock = installLock()
    const fetchSpy = trackingAnswers()

    saveTokens({ accessToken: 'first', refreshToken: 'r0', expiresIn: 3600 })
    const stop = startSessionKeeper()

    await vi.advanceTimersByTimeAsync(HOUR - LEAD + 1000)
    expect(fetchSpy).toHaveBeenCalledTimes(1)

    await vi.advanceTimersByTimeAsync(HOUR - LEAD + 1000)
    expect(fetchSpy, 'the second hour must refresh too, or the session quietly dies').toHaveBeenCalledTimes(2)
    expect(readSession()?.token).toBe('refreshed-2')

    stop()
  })

  it('stops when it is stopped, so a closed page cannot keep refreshing', async () => {
    vi.useFakeTimers()
    removeLock = installLock()
    const fetchSpy = trackingAnswers()

    saveTokens({ accessToken: 'first', refreshToken: 'r0', expiresIn: 3600 })
    startSessionKeeper()()

    await vi.advanceTimersByTimeAsync(2 * HOUR)
    expect(fetchSpy).not.toHaveBeenCalled()
  })
})

describe('two tabs refreshing at the same moment', () => {
  it('sends one refresh, and both tabs end up on the same token', async () => {
    removeLock = installLock()
    const fetchSpy = trackingAnswers()

    saveTokens({ accessToken: 'stale', refreshToken: 'r0', expiresIn: 3600 })
    const stale = readSession()!.token

    // Both tabs noticed the same 401 at the same moment and both call in.
    const [a, b] = await Promise.all([refreshSession(stale), refreshSession(stale)])

    expect(fetchSpy, 'the lock exists so that one refresh serves every open tab').toHaveBeenCalledTimes(1)
    expect(a?.token).toBe('refreshed-1')
    expect(b?.token).toBe('refreshed-1')
    expect(readSession()?.token).toBe('refreshed-1')
  })

  it('the second tab is not signed out by the first rotating the refresh token', async () => {
    /* Tracking rotates the refresh token, so the loser of this race is holding one that has just
     * been spent. If it went on to use it, Tracking would refuse and that tab would sign the person
     * out -- on a working session, in another tab, for no reason they could see. */
    removeLock = installLock()
    trackingAnswers()

    saveTokens({ accessToken: 'stale', refreshToken: 'r0', expiresIn: 3600 })
    const results = await Promise.all([
      refreshSession('stale'),
      refreshSession('stale'),
      refreshSession('stale'),
    ])

    expect(results.every((r) => r !== null)).toBe(true)
    expect(new Set(results.map((r) => r?.token)).size, 'every tab must land on one token').toBe(1)
    expect(readSession()).not.toBeNull()
  })

  it('CONTROL: without the lock they both call, which is what the lock is for', async () => {
    /* Not a test of the product -- a test of the two above. Under happy-dom there is no
     * navigator.locks, so `withLock` runs the work directly. If this control ever starts passing
     * with one call, the dedup is coming from somewhere else and the tests above are green for a
     * reason that has nothing to do with the lock. */
    /* happy-dom defines navigator.locks as null rather than leaving it off, and `withLock` keys off
     * `locks?.request`, so that -- not the property -- is what has to be absent here. */
    const locks = (navigator as Navigator & { locks?: { request?: unknown } | null }).locks
    expect(locks?.request, 'control must run WITHOUT a usable lock').toBeUndefined()
    const fetchSpy = trackingAnswers()

    saveTokens({ accessToken: 'stale', refreshToken: 'r0', expiresIn: 3600 })
    await Promise.all([refreshSession('stale'), refreshSession('stale')])

    expect(fetchSpy).toHaveBeenCalledTimes(2)
  })
})

describe('signing out', () => {
  it('clears all three keys, so no tab can resurrect the session', () => {
    saveTokens({ accessToken: 'a', refreshToken: 'r', expiresIn: 3600 }, 'ctan@example.com')
    clearSession(true)
    expect(localStorage.getItem(KEYS.token)).toBeNull()
    expect(localStorage.getItem(KEYS.refresh)).toBeNull()
    expect(localStorage.getItem(KEYS.expires)).toBeNull()
    expect(readSession()).toBeNull()
  })
})
