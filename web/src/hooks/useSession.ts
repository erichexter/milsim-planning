import { useSyncExternalStore } from 'react'
import { readSession, subscribe, type Session } from '@/lib/session'

/** The shared BLUFOR session; re-renders on sign-in, refresh and sign-out in any tab or in Tracking web. */
export function useSession(): Session | null {
  return useSyncExternalStore(subscribe, readSession, () => null)
}
