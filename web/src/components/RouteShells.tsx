import { useEffect } from 'react'
import { Navigate, Outlet } from 'react-router'
import { SignedOutShell } from './AppShell'
import { useSession } from '@/hooks/useSession'
import { LandingPage } from '@/pages/LandingPage'
import { startSessionKeeper } from '@/lib/session'

/** Pages that need a session but use the A01-style header (A02 "Account made"). */
export function SessionOnly() {
  const session = useSession()
  if (!session) return <Navigate to="/sign-in" replace />
  return (
    <SignedOutShell>
      <Outlet />
    </SignedOutShell>
  )
}

export function Root() {
  useEffect(() => startSessionKeeper(), [])
  return <Outlet />
}


/**
 * M01/M02 for a visitor, My plans for somebody already signed in (#991).
 *
 * The landing page sells Planning to a faction leader who has not decided yet. Showing it to a
 * leader who signed in this morning wastes the one screen they came for -- and the old redirect
 * sent a VISITOR to a sign-in page with no idea what they were signing in to.
 */
export function HomeOrLanding() {
  const session = useSession()
  return session ? <Navigate to="/plans" replace /> : <LandingPage />
}
