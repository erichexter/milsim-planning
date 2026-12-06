import { Navigate, type RouteObject } from 'react-router'
import { QueryClient } from '@tanstack/react-query'
import { AppShell } from '@/components/AppShell'
import { Root, SessionOnly } from '@/components/RouteShells'
import { SessionExpiredError } from '@/lib/session'
import { ApiError } from '@/lib/api'
import { SignInPage } from '@/pages/SignInPage'
import { ResetPasswordPage } from '@/pages/ResetPasswordPage'
import { WelcomePage } from '@/pages/WelcomePage'
import { ConfirmEmailPage } from '@/pages/ConfirmEmailPage'
import { MyPlansPage } from '@/pages/MyPlansPage'
import { AccountSettingsPage } from '@/pages/AccountSettingsPage'
import { HelpPage } from '@/pages/HelpPage'
import { NotFoundPage } from '@/pages/NotFoundPage'

export const makeQueryClient = () =>
  new QueryClient({
  defaultOptions: {
    queries: {
      // Never retry a refusal or a signed-out session; retry once on a server fault or a dropped line.
      retry: (count, err) => !(err instanceof SessionExpiredError) && !(err instanceof ApiError && err.status < 500) && count < 1,
      refetchOnWindowFocus: false,
    },
  },
})

export const routes: RouteObject[] = [
  {
    element: <Root />,
    children: [
      { path: '/', element: <Navigate to="/plans" replace /> },
      { path: '/sign-in', element: <SignInPage /> },
      { path: '/reset-password', element: <ResetPasswordPage /> },
      { element: <SessionOnly />, children: [{ path: '/welcome', element: <WelcomePage /> }] },
      {
        element: <AppShell />,
        children: [
          { path: '/plans', element: <MyPlansPage /> },
          { path: '/confirm-email', element: <ConfirmEmailPage /> },
          { path: '/settings', element: <Navigate to="/settings/account" replace /> },
          { path: '/settings/account', element: <AccountSettingsPage /> },
          { path: '/help', element: <HelpPage /> },
          { path: '*', element: <NotFoundPage /> },
        ],
      },
    ],
  },
]

