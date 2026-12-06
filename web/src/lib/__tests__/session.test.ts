import { describe, expect, it, vi, beforeEach } from 'vitest'
import { KEYS, clearSession, needsRefresh, readSession, refreshSession, saveTokens } from '../session'

beforeEach(() => {
  localStorage.clear()
  vi.restoreAllMocks()
})

describe('shared session (BUILD-PLAN 3.1)', () => {
  it('saves the Tracking token answer under fc_token, fc_refresh and fc_expires', () => {
    const before = Date.now()
    saveTokens({ accessToken: 'a1', refreshToken: 'r1', expiresIn: 3600 })
    expect(localStorage.getItem(KEYS.token)).toBe('a1')
    expect(localStorage.getItem(KEYS.refresh)).toBe('r1')
    expect(Number(localStorage.getItem(KEYS.expires))).toBeGreaterThanOrEqual(before + 3_600_000)
    expect(readSession()?.token).toBe('a1')
  })

  it('reads a session Tracking web made (fc_token only)', () => {
    localStorage.setItem(KEYS.token, 'from-tracking')
    expect(readSession()).toEqual({ token: 'from-tracking', refresh: null, expiresAt: null })
  })

  it('treats a missing fc_token as signed out and wipes a leftover refresh token', () => {
    localStorage.setItem(KEYS.refresh, 'stale')
    localStorage.setItem(KEYS.expires, '1')
    expect(readSession()).toBeNull()
    expect(localStorage.getItem(KEYS.refresh)).toBeNull()
    expect(localStorage.getItem(KEYS.expires)).toBeNull()
  })

  it('sign out clears all three keys', () => {
    saveTokens({ accessToken: 'a', refreshToken: 'r', expiresIn: 60 })
    clearSession()
    expect(Object.values(KEYS).map((k) => localStorage.getItem(k))).toEqual([null, null, null])
  })

  it('refreshes 12 minutes before expiry (80% of the 1-hour token)', () => {
    const now = 1_000_000
    expect(needsRefresh({ token: 't', refresh: 'r', expiresAt: now + 13 * 60_000 }, now)).toBe(false)
    expect(needsRefresh({ token: 't', refresh: 'r', expiresAt: now + 11 * 60_000 }, now)).toBe(true)
    expect(needsRefresh({ token: 't', refresh: null, expiresAt: now }, now)).toBe(false)
  })

  it('after a 401, uses a token another tab already refreshed instead of refreshing again', async () => {
    saveTokens({ accessToken: 'new-from-other-tab', refreshToken: 'r2', expiresIn: 3600 })
    const fetchSpy = vi.spyOn(globalThis, 'fetch')
    const s = await refreshSession('old-token')
    expect(s?.token).toBe('new-from-other-tab')
    expect(fetchSpy).not.toHaveBeenCalled()
  })

  it('rotates through POST /airsoft-api/auth/refresh', async () => {
    saveTokens({ accessToken: 'old', refreshToken: 'r1', expiresIn: 3600 })
    const fetchSpy = vi.spyOn(globalThis, 'fetch').mockResolvedValue(
      new Response(JSON.stringify({ accessToken: 'new', refreshToken: 'r2', expiresIn: 3600 }), { status: 200 }),
    )
    const s = await refreshSession('old')
    expect(fetchSpy).toHaveBeenCalledWith('/airsoft-api/auth/refresh', expect.objectContaining({ method: 'POST', credentials: 'omit' }))
    expect(JSON.parse((fetchSpy.mock.calls[0][1] as RequestInit).body as string)).toEqual({ refreshToken: 'r1' })
    expect(s?.token).toBe('new')
    expect(localStorage.getItem(KEYS.refresh)).toBe('r2')
  })

  it('a refused refresh signs out but keeps the email for the Session ended form', async () => {
    saveTokens({ accessToken: 'old', refreshToken: 'r1', expiresIn: 3600 }, 'dana.ruiz@example.com')
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response('{}', { status: 401 }))
    expect(await refreshSession('old')).toBeNull()
    expect(readSession()).toBeNull()
    expect(localStorage.getItem('blufor_last_email')).toBe('dana.ruiz@example.com')
  })

  it('a network failure during refresh keeps the session (offline is not signed out)', async () => {
    saveTokens({ accessToken: 'old', refreshToken: 'r1', expiresIn: 3600 })
    vi.spyOn(globalThis, 'fetch').mockRejectedValue(new TypeError('Failed to fetch'))
    await expect(refreshSession('old')).rejects.toThrow()
    expect(readSession()?.token).toBe('old')
  })
})
