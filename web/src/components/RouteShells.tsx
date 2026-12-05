import { useEffect } from 'react'
import { Navigate, Outlet } from 'react-router'
import { SignedOutShell } from './AppShell'
import { useSession } from '@/hooks/useSession'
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

