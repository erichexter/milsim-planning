import type { ReactNode } from 'react'
import type { Tone } from '@/components/ui'
import { ApiError, NetworkError } from './api'

export interface Notice {
  tone: Tone
  text: ReactNode
  sub?: ReactNode
  action?: 'reset'
}

/**
 * The password rule, and the one message that states it.
 *
 * Tracking owns the rule — `services/FieldCoord.Api/Program.cs`, `o.Password.RequiredLength = 10` —
 * and /auth/enter answers `invalidPassword` when it is broken. The client checks the same number
 * before asking, so somebody typing a short password is told at once rather than after a round trip.
 *
 * SHOWN, NOT ENFORCED, on the sign-in form. That page signs in as well as creates, and refusing to
 * send would lock out any account that predates the rule or was made by a path that skipped
 * Identity's validation. The hint costs nothing if that never happens; the refusal costs somebody
 * their account if it ever did. The server stays the one that decides.
 *
 * ONE STRING FOR BOTH PATHS. The hint and the server's answer must say the same thing, or a person
 * who sees both wonders whether they are two different problems. That is why it is exported rather
 * than written twice.
 */
export const MIN_PASSWORD_LENGTH = 10

export const passwordTooShort: Notice = {
  tone: 'error',
  text: `Choose a longer password (at least ${MIN_PASSWORD_LENGTH} characters).`,
}

/** A04: one message per server answer, inside the card above the email field. The email stays filled in. */
export function noticeFor(err: unknown, email: string): Notice {
  if (err instanceof NetworkError)
    return { tone: 'warn', text: 'BLUFOR could not be reached. Check your connection and try again.', sub: 'Planning needs a connection; nothing was sent.' }
  if (err instanceof ApiError) {
    switch (err.reason) {
      case 'wrongPassword':
        return { tone: 'error', text: `That password does not match the account for ${email}.`, sub: 'Try again or reset it. Your join link is kept.', action: 'reset' }
      case 'lockedOut':
        return { tone: 'warn', text: 'Sign-in is paused for 5 minutes after 5 wrong passwords.', sub: 'Reset your password to get in now.', action: 'reset' }
      case 'invalidPassword':
        return passwordTooShort
      case 'invalidEmail':
        return { tone: 'error', text: 'That does not look like an email address.' }
      case 'missingCredentials':
        return { tone: 'error', text: 'Enter your email and a password.' }
      case 'notAllowed':
        return { tone: 'warn', text: 'This account cannot sign in yet. Confirm your email first.' }
      case 'twoFactorRequired':
        return { tone: 'warn', text: 'This account uses two-factor sign-in. Sign in from the BLUFOR Tracking app instead.' }
      case 'rateLimited':
        return { tone: 'warn', text: 'Too many sign-ins from this network. Wait a few minutes, then try again.' }
      default:
        return { tone: 'error', text: err.status >= 500 ? 'BLUFOR did not answer. Nothing was changed; try again in a moment.' : err.message }
    }
  }
  return { tone: 'error', text: 'Something went wrong. Try again.' }
}

export const PAGE_NOTICES: Record<string, Notice> = {
  expired: { tone: 'info', text: 'Your session expired. Sign in again.', sub: 'Unsaved edits on the page are kept.' },
  signedOut: { tone: 'info', text: 'You are signed out of BLUFOR Planning and BLUFOR Tracking.' },
  undone: { tone: 'info', text: 'That account was removed. Sign in with your own email.' },
  reset: { tone: 'info', text: 'Your password was changed. Sign in with the new one.' },
}

