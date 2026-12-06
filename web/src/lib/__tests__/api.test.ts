import { describe, expect, it, vi, beforeEach } from 'vitest'
import { api, ApiError, NetworkError } from '../api'
import { readSession, saveTokens, SessionExpiredError } from '../session'

const ok = (body: unknown) => new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })

beforeEach(() => {
  localStorage.clear()
  vi.restoreAllMocks()
})

describe('Planning API client', () => {
  it('sends the shared token as a bearer to /plan/api, never cookies', async () => {
    saveTokens({ accessToken: 'tok', refreshToken: 'r', expiresIn: 3600 })
    const f = vi.spyOn(globalThis, 'fetch').mockResolvedValue(ok({ id: 1 }))
    await api('account')
    const [url, init] = f.mock.calls[0] as [string, RequestInit]
    expect(url).toBe('/plan/api/account')
    expect((init.headers as Record<string, string>).Authorization).toBe('Bearer tok')
    expect(init.credentials).toBe('omit')
  })

  it('on a 401 refreshes once and retries with the new token', async () => {
    saveTokens({ accessToken: 'old', refreshToken: 'r1', expiresIn: 3600 })
    const f = vi
      .spyOn(globalThis, 'fetch')
      .mockResolvedValueOnce(new Response('{}', { status: 401 }))
      .mockResolvedValueOnce(ok({ accessToken: 'new', refreshToken: 'r2', expiresIn: 3600 }))
      .mockResolvedValueOnce(ok({ fine: true }))
    expect(await api('account')).toEqual({ fine: true })
    expect(((f.mock.calls[2][1] as RequestInit).headers as Record<string, string>).Authorization).toBe('Bearer new')
  })

  it('a second 401 ends the session', async () => {
    saveTokens({ accessToken: 'old', refreshToken: 'r1', expiresIn: 3600 })
    vi.spyOn(globalThis, 'fetch')
      .mockResolvedValueOnce(new Response('{}', { status: 401 }))
      .mockResolvedValueOnce(ok({ accessToken: 'new', refreshToken: 'r2', expiresIn: 3600 }))
      .mockResolvedValueOnce(new Response('{}', { status: 401 }))
    await expect(api('account')).rejects.toBeInstanceOf(SessionExpiredError)
    expect(readSession()).toBeNull()
  })

  it('reads { error, reason, errorId } into an ApiError (O05 shows the id)', async () => {
    saveTokens({ accessToken: 'tok' })
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(
      new Response(JSON.stringify({ error: 'boom', reason: 'serverError', errorId: '7f3a-91c2' }), { status: 500 }),
    )
    const err = await api('plans').catch((e) => e)
    expect(err).toBeInstanceOf(ApiError)
    expect(err).toMatchObject({ status: 500, reason: 'serverError', errorId: '7f3a-91c2' })
  })

  it('a dropped connection is a NetworkError, and the session stays', async () => {
    saveTokens({ accessToken: 'tok' })
    vi.spyOn(globalThis, 'fetch').mockRejectedValue(new TypeError('Failed to fetch'))
    await expect(api('plans')).rejects.toBeInstanceOf(NetworkError)
    expect(readSession()?.token).toBe('tok')
  })

  it('with no session, nothing is sent', async () => {
    const f = vi.spyOn(globalThis, 'fetch')
    await expect(api('plans')).rejects.toBeInstanceOf(SessionExpiredError)
    expect(f).not.toHaveBeenCalled()
  })
})
