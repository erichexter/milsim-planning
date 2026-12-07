import { Navigate, type RouteObject } from 'react-router'
import { QueryClient } from '@tanstack/react-query'
import { AppShell } from '@/components/AppShell'
import { HomeOrLanding, Root, SessionOnly } from '@/components/RouteShells'
import { SessionExpiredError } from '@/lib/session'
import { ApiError } from '@/lib/api'
import { SignInPage } from '@/pages/SignInPage'
import { ResetPasswordPage } from '@/pages/ResetPasswordPage'
import { WelcomePage } from '@/pages/WelcomePage'
import { ConfirmEmailPage } from '@/pages/ConfirmEmailPage'
import { MyPlansPage } from '@/pages/MyPlansPage'
import { AccountSettingsPage } from '@/pages/AccountSettingsPage'
import { ApiTokensPage } from '@/pages/ApiTokensPage'
import { HelpPage } from '@/pages/HelpPage'
import { NotFoundPage } from '@/pages/NotFoundPage'
import { GalleryPage } from '@/pages/GalleryPage'
import { TokensPage } from '@/pages/TokensPage'
import { PlanStepEventPage } from '@/pages/PlanStepEventPage'
import { PlanStepSidePage } from '@/pages/PlanStepSidePage'
import { PlacesToClaimPage } from '@/pages/PlacesToClaimPage'
import { CoLeaderInvitePage } from '@/pages/CoLeaderInvitePage'
import { FactionSettingsPage } from '@/pages/FactionSettingsPage'
import { RecruitingPage } from '@/pages/RecruitingPage'
import { RosterPage } from '@/pages/RosterPage'
import { RosterImportPage } from '@/pages/RosterImportPage'
import { PlanStepPeoplePage } from '@/pages/PlanStepPeoplePage'
import { ChangeRequestsPage } from '@/pages/ChangeRequestsPage'
import { RequestChangePage } from '@/pages/RequestChangePage'
import { RadioPage } from '@/pages/RadioPage'
import { AnnouncementsPage } from '@/pages/AnnouncementsPage'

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
      /* M01/M02 for a visitor, My plans for somebody already signed in (#991).
        *
        * The landing page sells Planning to a faction leader who has not decided yet. Showing it
        * to a leader who signed in this morning wastes the one screen they came for, and
        * redirecting a VISITOR to /plans sent them to a sign-in page with no idea what they were
        * signing in to. */
      { path: '/', element: <HomeOrLanding /> },
      { path: '/sign-in', element: <SignInPage /> },
      /* The DS2 component gallery (#976), outside the session on purpose: the screenshot harness
       * must be able to shoot it even when sign-in is broken, which is when a token regression is
       * most likely to be the thing that broke it. Nothing here reads a plan or an account. */
      { path: '/gallery', element: <GalleryPage /> },
      { path: '/gallery/tokens', element: <TokensPage /> },
      { path: '/reset-password', element: <ResetPasswordPage /> },
      /* A05 (#1010). Outside the session shell: whoever opens this link may not be signed in
       * yet, and the page tells them which address to sign in as. */
      { path: '/staff-invite/:token', element: <CoLeaderInvitePage /> },
      { element: <SessionOnly />, children: [{ path: '/welcome', element: <WelcomePage /> }] },
      {
        element: <AppShell />,
        children: [
          { path: '/plans', element: <MyPlansPage /> },
          /* C01, step 1 of Plan my side (#993). Step 2 is #994 and builds /plans/new/side. */
          { path: '/plans/new', element: <PlanStepEventPage /> },
          /* C02, step 2 (#994). This is where the plan is made: the API needs a side name. */
          { path: '/plans/new/side', element: <PlanStepSidePage /> },
          /* S03 (#1010). The plan sidebar around it is #1009's. */
          { path: '/plans/:planId/settings', element: <FactionSettingsPage /> },
          /* Recruiting E04 (#1003). The plan sidebar around it is #1009's, so this is the panel
           * on its own until that lands. */
          { path: '/plans/:planId/recruiting', element: <RecruitingPage /> },
          /* C03b (#1002). The plan sidebar around it is #1009's. */
          { path: '/plans/:planId/recruiting/places', element: <PlacesToClaimPage /> },
          { path: '/plans/:planId/roster', element: <RosterPage /> },
          /* R03 and R04 (#1001): upload, match columns, check rows, import. The plan sidebar
           * around it is #1009's. */
          { path: '/plans/:planId/roster/import', element: <RosterImportPage /> },
          /* C03 and C03c (#1001), step 3 of Plan my side. The plan already exists by now -- step 2
           * makes it, because the API needs a side name -- so this step carries its id. A leader
           * who lands on /plans/new/people after the draft was cleared matches here with the id
           * "new" and is sent back to step 1 rather than shown a broken screen. */
          { path: '/plans/:planId/people', element: <PlanStepPeoplePage /> },
          /* R05 (#1038). The plan sidebar around it is #1009's. */
          { path: '/plans/:planId/change-requests', element: <ChangeRequestsPage /> },
          /* The player's "Ask to change squad" (#1038, P08). The player home that links here is #1037's. */
          { path: '/plans/:planId/request-change', element: <RequestChangePage /> },
          /* CM2 (#1032). The plan sidebar around it is #1009's. */
          { path: '/plans/:planId/radio', element: <RadioPage /> },
          /* CM1 (#1034). The plan sidebar around it is #1009's. */
          { path: '/plans/:planId/announcements', element: <AnnouncementsPage /> },
          { path: '/confirm-email', element: <ConfirmEmailPage /> },
          { path: '/settings', element: <Navigate to="/settings/account" replace /> },
          { path: '/settings/account', element: <AccountSettingsPage /> },
          /* AI assistant access (#1015). No board: it follows the DS2 controls. */
          { path: '/settings/tokens', element: <ApiTokensPage /> },
          { path: '/help', element: <HelpPage /> },
          { path: '*', element: <NotFoundPage /> },
        ],
      },
    ],
  },
]

