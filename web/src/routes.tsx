import { Navigate, type RouteObject } from 'react-router'
import { JoinPage } from '@/pages/JoinPage'
import { ClaimPage } from '@/pages/ClaimPage'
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
import { PlanBillingPage } from '@/pages/PlanBillingPage'
import { ApiTokensPage } from '@/pages/ApiTokensPage'
import { HelpPage } from '@/pages/HelpPage'
import { NotFoundPage } from '@/pages/NotFoundPage'
import { GalleryPage } from '@/pages/GalleryPage'
import { TokensPage } from '@/pages/TokensPage'
import { PlanStepEventPage } from '@/pages/PlanStepEventPage'
import { PlanStepSidePage } from '@/pages/PlanStepSidePage'
import { PlacesToClaimPage } from '@/pages/PlacesToClaimPage'
import { CoLeaderInvitePage } from '@/pages/CoLeaderInvitePage'
import { DangerZonePage } from '@/pages/DangerZonePage'
import { FactionSettingsPage } from '@/pages/FactionSettingsPage'
import { RecruitingPage } from '@/pages/RecruitingPage'
import { RosterPage } from '@/pages/RosterPage'
import { ReadyPage } from '@/pages/ReadyPage'
import { RosterImportPage } from '@/pages/RosterImportPage'
import { PlanStepPeoplePage } from '@/pages/PlanStepPeoplePage'
import { OverviewRoute } from '@/pages/OverviewRoute'
import { PlanWorkspace, RequireStaff } from '@/components/PlanWorkspace'
import { ChangeRequestsPage } from '@/pages/ChangeRequestsPage'
import { RequestChangePage } from '@/pages/RequestChangePage'
import { RadioPage } from '@/pages/RadioPage'
import { AnnouncementsPage } from '@/pages/AnnouncementsPage'
import { PlayerHomePage } from '@/pages/PlayerHomePage'
import { MapEditorPage } from '@/pages/MapEditorPage'
import { MapPage } from '@/pages/MapPage'
import { PlayerMapPage } from '@/pages/PlayerMapPage'
import { SendPage } from '@/pages/SendPage'
import { TrackingPage } from '@/pages/TrackingPage'
import { GameDayPage } from '@/pages/GameDayPage'
import { UnitsPage } from '@/pages/UnitsPage'
import { BriefingPage } from '@/pages/BriefingPage'
import { BriefingRoute } from '@/pages/BriefingRoute'
import { BriefingPrintPage } from '@/pages/BriefingPrintPage'
import { FieldsPage } from '@/pages/FieldsPage'
import { FieldPage } from '@/pages/FieldPage'
import { FieldEventNewPage } from '@/pages/FieldEventNewPage'
import { FieldEventPage } from '@/pages/FieldEventPage'
import { SignUpPage } from '@/pages/SignUpPage'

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
      { path: '/join/:slug', element: <JoinPage /> },
      { path: '/staff-invite/:token', element: <CoLeaderInvitePage /> },
      /* A personal claim link (#1228). Outside the shell like the join page: the person is not on the side yet. */
      { path: '/claim/:token', element: <ClaimPage /> },
      /* K03, a field event's sign-up page (#1090). Outside the shell like the join page: whoever opens it has
       * no account yet. The API shows it only once the organizer publishes sign-up. */
      { path: '/events/:eventId/sign-up', element: <SignUpPage /> },
      { element: <SessionOnly />, children: [{ path: '/welcome', element: <WelcomePage /> }] },
      {
        element: <AppShell />,
        children: [
          { path: '/plans', element: <MyPlansPage /> },
          /* C01, step 1 of Plan my side (#993). Step 2 is #994 and builds /plans/new/side. */
          { path: '/plans/new', element: <PlanStepEventPage /> },
          /* C02, step 2 (#994). This is where the plan is made: the API needs a side name. */
          { path: '/plans/new/side', element: <PlanStepSidePage /> },
          /* The faction workspace (#1009): the sidebar on a desktop, tabs on a phone, and the
           * plan sub-page inside it. The overview (E01/E02) is the index. Edit routes guard
           * themselves with RequireStaff, which shows E03 to a unit leader. */
          {
            path: '/plans/:planId',
            element: <PlanWorkspace />,
            children: [
              { index: true, element: <OverviewRoute /> },
              /* Recruiting E04 (#1003) and C03b places (#1002): staff only (E03 for a unit leader). */
              { path: 'recruiting', element: <RequireStaff><RecruitingPage /></RequireStaff> },
              { path: 'recruiting/places', element: <RequireStaff><PlacesToClaimPage /></RequireStaff> },
              /* Roster view (R01): anyone on the side may read it, so no guard. */
              { path: 'roster', element: <RosterPage /> },
              /* R03 and R04 (#1001). STAFF ONLY: it writes to the roster. */
              { path: 'roster/import', element: <RequireStaff><RosterImportPage /></RequireStaff> },
              /* S03 (#1010): staff only. */
              { path: 'settings', element: <RequireStaff><FactionSettingsPage /></RequireStaff> },
              /* CM2 (#1032): a player reads their own nets, so no guard; the page hides editing. */
              { path: 'radio', element: <RadioPage /> },
              /* CM1 (#1034): a player reads the announcements sent to them, so no guard. */
              { path: 'announcements', element: <AnnouncementsPage /> },
              /* R05 (#1038): unit leaders see their own unit's requests, so no staff guard; the API
               * refuses a plain player and the page shows that. */
              { path: 'change-requests', element: <ChangeRequestsPage /> },
              /* P08 (#1038): the player's "Ask to change squad". */
              { path: 'request-change', element: <RequestChangePage /> },
              /* P05 and P06, the player home (#1037): the player's own page, so no guard. */
              { path: 'home', element: <PlayerHomePage /> },
              /* MP2, the map editor (#1028): Tracking's editor, vendored, saving to Planning. Staff only. */
              { path: 'map/edit', element: <RequireStaff><MapEditorPage /></RequireStaff> },
              /* MP1, the map at a glance (#1027). Staff only, like the editor. */
              { path: 'map', element: <RequireStaff><MapPage /></RequireStaff> },
              /* MP3, the player map view (#1030): anyone on the side; the API filters points and zones
               * by audience, so no guard. */
              { path: 'map/player', element: <PlayerMapPage /> },
              /* C04 (#1008): where Plan my side ends. Staff only, like the Recruiting page it summarises.
               * Appended at the END of the group, in issue order. */
              { path: 'ready', element: <RequireStaff><ReadyPage /></RequireStaff> },
              /* G01 (#1050): the send check and preview. Staff only: the API refuses a unit leader, and E03 shows. */
              { path: 'send', element: <RequireStaff><SendPage /></RequireStaff> },
              /* H01 (#1020) for staff, H03 (#1021) for a unit leader. UnitsPage picks by role, so no guard: the
               * API refuses a leader's edit anyway. */
              { path: 'units', element: <UnitsPage /> },
              /* B01, the briefing editor (#1023), for staff. A player who opens this path gets the reader (#1024), so the sidebar link is the same for everyone. */
              { path: 'briefing', element: <BriefingRoute /> },
              /* B02 and B03, the briefing as a player reads it (#1024). No guard: the API returns only what the reader may see. */
              { path: 'briefing/read', element: <BriefingPage /> },
              /* B04, the briefing on A4 (#1025). Anyone on the side: the API filters sections and nets by role. */
              { path: 'briefing/print', element: <BriefingPrintPage /> },
              /* G03 (#1056): the side in Tracking, with the counts Tracking really has. Staff only: the API refuses a unit leader, and E03 shows. */
              { path: 'tracking', element: <RequireStaff><TrackingPage /></RequireStaff> },
              /* S04 (#1068). Withdraw the side, or delete an empty plan. */
              { path: 'settings/danger', element: <RequireStaff><DangerZonePage /></RequireStaff> },
              /* G05 (#1069): who checked in to Tracking, from game day only. Staff only. */
              { path: 'game-day', element: <RequireStaff><GameDayPage /></RequireStaff> },
            ],
          },
          /* C03 and C03c (#1001), step 3 of Plan my side. It is a WIZARD step, not a
           * workspace page: it keeps the wizard chrome and not the plan sidebar, so it
           * stays beside the other /plans/new steps. */
          { path: '/plans/:planId/people', element: <PlanStepPeoplePage /> },
          { path: '/confirm-email', element: <ConfirmEmailPage /> },
          { path: '/settings', element: <Navigate to="/settings/account" replace /> },
          { path: '/settings/account', element: <AccountSettingsPage /> },
          /* S02 (#1012). Free during beta, with a small usage summary. */
          { path: '/settings/billing', element: <PlanBillingPage /> },
          /* AI assistant access (#1015). No board: it follows the DS2 controls. */
          { path: '/settings/tokens', element: <ApiTokensPage /> },
          { path: '/help', element: <HelpPage /> },
          /* Path B (#1087): your fields, and the field page K00. Not plan pages: a field outlives each
           * year's plan. The API answers 404 to anybody not on the field's staff. */
          { path: '/fields', element: <FieldsPage /> },
          { path: '/fields/:fieldId', element: <FieldPage /> },
          /* K01 (#1088): this year's event at the field, copied from last year or from the template. */
          { path: '/fields/:fieldId/new-event', element: <FieldEventNewPage /> },
          /* K02, the event page (#1089): both sides of one field event. The API checks the caller leads both. */
          { path: '/fields/:fieldId/events/:eventId', element: <FieldEventPage /> },
          { path: '*', element: <NotFoundPage /> },
        ],
      },
    ],
  },
]

