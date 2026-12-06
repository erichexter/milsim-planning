import { ApiError, NetworkError, readProblem } from './api'
import { readSession, saveTokens, type TokenAnswer } from './session'

/**
 * The BLUFOR account lives in BLUFOR Tracking (the identity provider). These calls go straight to
 * Tracking's public API at /airsoft-api on the same origin, exactly as Tracking web does.
 */
const TRACKING_API = '/airsoft-api'

/** Why /auth/enter refused, as Tracking names it (TR/AuthEnter.cs). */
export type EnterReason =
  | 'wrongPassword'
  | 'lockedOut'
  | 'notAllowed'
  | 'twoFactorRequired'
  | 'missingCredentials'
  | 'invalidEmail'
  | 'invalidPassword'
  | 'accountNotCreated'
  | 'rateLimited'

async function call(path: string, init: RequestInit): Promise<Response> {
  try {
    return await fetch(`${TRACKING_API}${path}`, {
      ...init,
      credentials: 'omit',
      headers: { 'Content-Type': 'application/json', Accept: 'application/json', ...init.headers },
    })
  } catch {
    throw new NetworkError()
  }
}

/**
 * Sign in or create the account in one step (POST /auth/enter). Saves the shared session.
 * Returns whether a new account was made (A02 "Account made").
 */
export async function enter(email: string, password: string): Promise<{ created: boolean }> {
  const res = await call('/auth/enter', { method: 'POST', body: JSON.stringify({ email, password }) })
  if (!res.ok) throw await readProblem(res)
  const body = (await res.json()) as TokenAnswer & { created?: boolean }
  saveTokens(body, email.trim().toLowerCase())
  return { created: body.created === true }
}

/** Sends a reset code to the address (Tracking answers the same for every input). */
export async function requestPasswordReset(email: string): Promise<void> {
  const res = await call('/auth/password-reset/request', { method: 'POST', body: JSON.stringify({ email }) })
  if (!res.ok) throw await readProblem(res)
}

export async function confirmPasswordReset(email: string, code: string, newPassword: string): Promise<void> {
  const res = await call('/auth/password-reset/confirm', {
    method: 'POST',
    body: JSON.stringify({ email, code, newPassword }),
  })
  if (!res.ok) throw await readProblem(res)
}

/**
 * "Not you? Undo" (A02): deletes the account Tracking just made. Only offered in the first 10 minutes
 * (Tracking's undo window); later this would be a full account deletion, which belongs in Settings.
 */
export async function undoNewAccount(): Promise<void> {
  const session = readSession()
  if (!session) throw new ApiError(401, 'signedOut', 'You are signed out.')
  const res = await call('/auth/account', { method: 'DELETE', headers: { Authorization: `Bearer ${session.token}` } })
  if (!res.ok) throw await readProblem(res)
}
