import { readSession, refreshSession, clearSession, SessionExpiredError } from './session'

/** The Planning API, same origin: /plan/api. */
export const API_BASE = '/plan/api'

/** An answer from the server with a machine `reason` (and an `errorId` for server faults, shown on O05). */
export class ApiError extends Error {
  status: number
  reason: string
  errorId: string | null
  retryAfter: number | null
  constructor(status: number, reason: string, message: string, errorId: string | null = null, retryAfter: number | null = null) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.reason = reason
    this.errorId = errorId
    this.retryAfter = retryAfter
  }
}

/** BLUFOR could not be reached at all (offline, DNS, the tunnel). Nothing was sent or changed. */
export class NetworkError extends Error {
  constructor() {
    super('BLUFOR could not be reached. Check your connection and try again.')
    this.name = 'NetworkError'
  }
}

export async function readProblem(res: Response): Promise<ApiError> {
  let body: { error?: string; reason?: string; errorId?: string | null } = {}
  try {
    body = await res.json()
  } catch {
    /* not JSON */
  }
  const retry = Number(res.headers.get('Retry-After'))
  return new ApiError(
    res.status,
    body.reason ?? (res.status === 429 ? 'rateLimited' : `http${res.status}`),
    body.error ?? (res.status >= 500 ? 'BLUFOR did not answer.' : 'The request was refused.'),
    body.errorId ?? null,
    Number.isFinite(retry) && retry > 0 ? retry : null,
  )
}

async function send(path: string, init: RequestInit, token: string): Promise<Response> {
  try {
    return await fetch(`${API_BASE}/${path.replace(/^\//, '')}`, {
      ...init,
      credentials: 'omit',
      headers: {
        Accept: 'application/json',
        /* FormData sets its OWN Content-Type, with the multipart boundary in it. Naming
         * application/json here made the server read an upload as JSON and refuse it, and the
         * boundary is generated per request, so it cannot be written out by hand. */
        ...(init.body && !(init.body instanceof FormData) ? { 'Content-Type': 'application/json' } : {}),
        ...init.headers,
        Authorization: `Bearer ${token}`,
      },
    })
  } catch {
    throw new NetworkError()
  }
}

/**
 * Calls the Planning API with the shared session's bearer token. On a 401 it refreshes once (another tab
 * may already have) and retries; a second 401 ends the session (A04 "Your session expired").
 */
export async function api<T>(path: string, init: RequestInit = {}): Promise<T> {
  const session = readSession()
  if (!session) throw new SessionExpiredError()

  let res = await send(path, init, session.token)
  if (res.status === 401) {
    let next = null
    try {
      next = await refreshSession(session.token)
    } catch {
      throw new NetworkError()
    }
    if (!next) throw new SessionExpiredError()
    res = await send(path, init, next.token)
    if (res.status === 401) {
      clearSession(true)
      throw new SessionExpiredError()
    }
  }
  if (!res.ok) throw await readProblem(res)
  return (res.status === 204 ? undefined : await res.json()) as T
}

/**
 * A GET for a page that ANYBODY can open, signed in or not.
 *
 * `api` throws SessionExpiredError when there is no session, which is right for every screen
 * inside the product and wrong for the join page. P01 is a link in a Facebook group: the person
 * opening it has no account yet, and that is the whole point of the page.
 *
 * It sends no Authorization header at all, so a stale token cannot turn a public page into a 401.
 */
export async function publicGet<T>(path: string): Promise<T> {
  const res = await fetch(`${API_BASE}${path}`, { headers: { Accept: 'application/json' } })
  if (!res.ok) throw await readProblem(res)
  return (res.status === 204 ? undefined : await res.json()) as T
}

export const get = <T>(path: string) => api<T>(path)
export const put = <T>(path: string, body: unknown) => api<T>(path, { method: 'PUT', body: JSON.stringify(body) })
export const post = <T>(path: string, body?: unknown) =>
  api<T>(path, { method: 'POST', body: body === undefined ? undefined : JSON.stringify(body) })
export const patch = <T>(path: string, body: unknown) =>
  api<T>(path, { method: 'PATCH', body: JSON.stringify(body) })
export const del = <T>(path: string) => api<T>(path, { method: 'DELETE' })

/** A multipart upload. The browser sets Content-Type, so `api` must not. */
export const upload = <T>(path: string, form: FormData) => api<T>(path, { method: 'POST', body: form })

// ── Planning API shapes ──────────────────────────────────────────────────────

export interface Account {
  id: string
  email: string
  displayName: string | null
  emailConfirmed: boolean
  emailConfirmedAt: string | null
  createdAt: string
  via: string
  /** Does My plans have anything for this account? Lets the page pick O02 before the plans arrive (#1133). */
  hasAnyPlan: boolean
}

/** One side the account leads, and what happens to it on delete (S01). */
export interface OwnedPlanFate {
  planId: string
  /** The short side label, e.g. "Raven". */
  side: string
  eventName: string
  isDraft: boolean
  /** The co-leader the side goes to, e.g. "ATLAS (Jo Park)". Null means the side is deleted. */
  goesTo: string | null
}

/** What the S01 delete-account card lists (#1012). */
export interface AccountDeletionPreview {
  ownedPlans: OwnedPlanFate[]
}

/** S02's "This year" tiles: real counts from the person's own sides (#1012). */
export interface AccountBillingView {
  sidesPlanned: number
  largestSidePlayers: number
  largestSideName: string | null
  filesStoredBytes: number
}

/** A personal access token for an AI assistant (#1015). The list never carries the token itself. */
export interface AccessToken {
  id: string
  name: string
  scope: 'read' | 'write'
  /** "bpt_k3Xa": enough to tell two tokens apart, not enough to use one. */
  hint: string
  createdAt: string
  expiresAt: string
  lastUsedAt: string | null
}

/** The create reply: the only time `token` is ever sent. */
export interface AccessTokenMade {
  details: AccessToken
  token: string
}

// ── Radio nets, CM2 (#1032) ─────────────────────────────────────────────────

export interface RadioChannel {
  id: string
  label: string
  frequencyMHz: number
  needsLicense: boolean
  lowPower: boolean
}

export interface RadioRegion {
  id: string
  name: string
  note: string
}

export interface RadioNet {
  id: string
  name: string
  unitKind: 'side' | 'platoon' | 'squad'
  unitId: string | null
  unitName: string
  primary: RadioChannel
  alternate: RadioChannel | null
  check: 'ok' | 'conflict' | 'license' | 'notInRegion'
}

export interface RadioView {
  sideName: string
  shortName: string
  region: RadioRegion
  regions: RadioRegion[]
  channels: RadioChannel[]
  marshal: RadioChannel | null
  nets: RadioNet[]
  conflicts: { channelLabel: string; frequencyMHz: number; nets: string[]; marshal: boolean }[]
  canEdit: boolean
  units: { id: string; kind: 'platoon' | 'squad'; name: string }[]
  log: { at: string; who: string; text: string }[]
}

/** Who an announcement is for (CM1, #1034). */
export type AudienceKey = 'everyone' | 'leaders' | 'coLeaders' | 'notInSquad'

export interface AudienceOption {
  key: AudienceKey
  label: string
  emailCount: number
}

/** CM1's compose card. `noAccountYet` people are on the side but cannot be emailed. */
export interface ComposeView {
  sideName: string
  shortName: string
  audiences: AudienceOption[]
  noAccountYet: number
  factsDraft: { subject: string; body: string; changedAt: string } | null
}

/**
 * One sent announcement. `sending` is true until the per-recipient results are written. The three
 * counts are for staff and come back null for anybody else.
 */
export interface Announcement {
  id: string
  subject: string
  body: string
  sentAt: string
  recipientCount: number | null
  audience: AudienceKey
  delivered: number | null
  failed: number | null
  sending: boolean
}

export interface Delivery {
  address: string
  status: 'sent' | 'failed'
  error: string | null
  at: string
}

/** The player home, P05 and P06 (#1037): the caller's own row, squad, nets and news, never an address. */
export interface PlayerHome {
  sideName: string
  shortName: string
  eventName: string
  startsOn: string | null
  endsOn: string | null
  startsAtTime: string | null
  gateOpensAtTime: string | null
  gateOpensAt: string | null
  status: string | null
  name: string
  callsign: string | null
  role: string | null
  unitRole: 'Player' | 'SquadLeader' | 'PlatoonLeader'
  platoonName: string | null
  squadName: string | null
  platoonLeader: string | null
  factionLeader: string | null
  squad: { name: string; callsign: string | null; role: string | null; isMe: boolean; askedToMove: boolean }[]
  nets: { name: string; unitName: string; primary: string; alternate: string | null }[]
  announcements: { subject: string; body: string; sentAt: string }[]
  changeRequestPending: boolean
}

/** A plan the leader led before, as C06's "Copy from" list shows it (#1039). */
export interface CopySource {
  id: string
  sideName: string
  shortName: string
  eventName: string
  startsOn: string | null
  endsOn: string | null
  players: number
  platoons: number
  squads: number
  sections: number
  nets: number
}

// ── Change requests, R05 and P08 (#1038) ────────────────────────────────────

export type ChangeKind = 'squad' | 'platoon' | 'other'

export interface BoardRequest {
  id: string
  status: 'Pending' | 'Approved' | 'Denied'
  kind: ChangeKind
  note: string
  commanderNote: string | null
  createdAt: string
  resolvedAt: string | null
  player: { id: string; name: string; callsign: string | null; team: string | null; platoonId: string | null; squadId: string | null; now: string }
  targetPlatoonId: string | null
  targetSquadId: string | null
  target: string | null
  /** Squad id → how many of the requester's team are already in it. */
  teamMatesBySquad: Record<string, number>
}

export interface ChangeRequestBoard {
  shortName: string
  canDecide: boolean
  waiting: BoardRequest[]
  approved: BoardRequest[]
  denied: BoardRequest[]
  squads: { id: string; name: string; platoonId: string; platoonName: string; players: number }[]
}

export interface MyChangeRequest {
  id: string
  note: string
  status: 'Pending' | 'Approved' | 'Denied'
  commanderNote: string | null
  createdAt: string
  resolvedAt: string | null
  kind: ChangeKind
  target: string | null
}

export interface MyAssignment {
  id: string
  name: string
  callsign: string | null
  teamAffiliation: string | null
  role: string | null
  platoon: { id: string; name: string } | null
  squad: { id: string; name: string } | null
  isAssigned: boolean
}

export interface UnitsTree {
  platoons: { id: string; name: string; isCommandElement: boolean; squads: { id: string; name: string; players: unknown[] }[] }[]
}

/* The Units builder hierarchy (H01, #1020): GET /plans/{id}/units → RosterHierarchyDto. One player row
 * never carries an email; the page shows a callsign and a name only. */
export interface UnitPlayer {
  id: string
  name: string
  callsign: string | null
  teamAffiliation: string | null
  /** The free-text label ("XO", "Medic"). It gives no rights. */
  role: string | null
  /** The real unit role (#1247). It is what gives leader rights, so the badges read this and not the label. */
  unitRole?: 'Player' | 'SquadLeader' | 'PlatoonLeader'
}
export interface UnitSquad {
  id: string
  name: string
  players: UnitPlayer[]
}
export interface UnitPlatoon {
  id: string
  name: string
  isCommandElement: boolean
  hqPlayers: UnitPlayer[]
  squads: UnitSquad[]
}
export interface UnitsHierarchy {
  platoons: UnitPlatoon[]
  unassignedPlayers: UnitPlayer[]
}

export interface ConfirmationState {
  confirmed: boolean
  email: string
  confirmedAt: string | null
  codeSentAt: string | null
  codeExpiresAt: string | null
}

export type PlanRole = 'owner' | 'coLeader' | 'platoonLeader' | 'squadLeader' | 'player'

export interface PlanSummary {
  id: string
  eventName: string
  sideName: string
  /** The short name, or the full one when there is none. O01 writes "164 / 200 on Raven". */
  shortName: string
  sideColor: string
  startsOn: string | null
  endsOn: string | null
  fieldName: string | null
  status: 'Draft' | 'Recruiting' | 'InTracking' | 'Ended'
  myRole: PlanRole
  /** Places held, and the side's own cap (#1003). O01 draws "164 / 200 on Raven". */
  onTheSide: number
  cap: number | null
  /** "Ready to send" for a side the person owns that is not sent yet (#1050). Null on every other row. */
  readiness?: SendReadiness | null
}

/**
 * How ready a side is to send, in the one wording of the product: "1 of 7 ready", "Ready" or
 * "Ready · 2 to look at" (#1050). My plans and the send check read the same numbers.
 */
export interface SendReadiness {
  requiredTotal: number
  requiredReady: number
  toLookAt: number
  text: string
}

/** One line of the send check, G01. `state`: ok, warn (to look at) or fail (blocks the send). */
export interface SendCheckRow {
  key: string
  state: 'ok' | 'warn' | 'fail'
  title: string
  detail: string
  actionLabel: string | null
  /** Relative to the plan: `roster` is `/plans/:id/roster`. */
  actionPath: string | null
  items: string[]
}

export interface SendPreviewItem { key: string; title: string; detail: string }
export interface SendNotSent { key: string; label: string; detail: string | null }

export interface SendCheck {
  heading: { sideName: string; shortName: string; eventName: string; opforName: string; eveningLabel?: string | null; eveningPassed?: boolean }
  readiness: SendReadiness
  canSend: boolean
  required: SendCheckRow[]
  recommended: SendCheckRow[]
  preview: SendPreviewItem[]
  notSent: SendNotSent[]
}

/** A Tracking game the sender owns, for "Send into a game you own". */
export interface OwnedGame { id: string; name: string; startsAt: string; state: string; memberCount: number }

/** What a send into an owned game does to its roster, counted by the server with the same merge the send runs (#1053). */
export interface MergePreview {
  gameId: string
  gameName: string
  added: number
  updated: number
  unchanged: number
  keptHigherRole: number
  onlyInTracking: number
  ownerSkipped: number
  problems: string[]
}

/** One place to claim, on C03b (#1002). */
export interface PlaceRow {
  id: string
  name: string
  from: string | null
  status: 'open' | 'claimedByOwnLink' | 'needsApproval' | 'closed'
  email: string | null
  callsign: string | null
  hasAccount: boolean
}

export interface PlacesView {
  sideName: string
  slug: string | null
  places: PlaceRow[]
  open: number
  claimed: number
  needApproval: number
}

/** The public join page (#1005, board P01). Everything here is public. */
export interface JoinPageView {
  sideName: string
  eventName: string
  startsOn: string | null
  endsOn: string | null
  isOpen: boolean
  placesLeft: number | null
  waitlistWhenFull: boolean
  shortName: string | null
  invitedBy: string | null
  about: string | null
  fieldName: string | null
  ticketUrl: string | null
  cap: number | null
  taken: number
  closesAt: string | null
  approveOffListJoins: boolean
}

/** Where one person stands with one side (#1006, boards P03, P03b, P04). */
export interface MyJoinState {
  planId: string | null
  sideName: string
  shortName: string | null
  eventName: string
  status: 'none' | 'OnTheSide' | 'WaitingForApproval' | 'Waitlisted' | 'Offered' | 'Lapsed' | 'Declined'
  linkIsOpen: boolean
  linkClosedAt: string | null
  sideIsFull: boolean
  waitlistWhenFull: boolean
  waitlistPosition: number | null
  offerExpiresAt: string | null
  callsign: string | null
  sentToTracking: boolean
}

/** The Recruiting page (#1003, board E04). */
export interface RecruitingView {
  sideName: string
  slug: string | null
  isOpen: boolean
  closesAt: string | null
  openCount: number
  onTheSide: number
  waitingForApproval: number
  waitlisted: number
  placesToClaim: number
  cap: number | null
  waitlistWhenFull: boolean
  approveOffListJoins: boolean
  /* C04's ready-to-paste post names the event and the date. A Facebook group sees a dozen posts
     a day, and "we are recruiting" tells nobody which game. */
  eventName: string | null
  startsOn: string | null
  /** True when the close time comes from the event dates, so it moves when they move. */
  closesFollowsEvent?: boolean
}

// ── Faction overview (E01/E02, #1009) ──────────────────────────────────────────

export interface OverviewFacts {
  eventName: string
  sideName: string
  shortName: string
  sideColor: string
  status: 'Draft' | 'Recruiting' | 'InTracking' | 'Ended'
  opforName: string
  startsOn: string | null
  endsOn: string | null
  fieldName: string | null
  eventSiteUrl: string | null
  joinSlug: string | null
  gateOpensAtTime: string | null
  startsAtTime: string | null
  endsAtTime: string | null
  timeZone: string | null
}

export interface OverviewCounts {
  signedUp: number
  cap: number | null
  inASquad: number
  notAssigned: number
  changeRequestsWaiting: number
  /** Whole days to the start date, or null when no date is set (the card is left out). */
  daysToEvent: number | null
}

export interface OverviewLeader {
  /** Absent in the player shell (#1245): a plain player does not get account ids. */
  accountId?: string
  name: string
  callsign: string | null
  roleLabel: string
}

export interface OverviewActivity {
  text: string
  icon: string
  at: string
  via: string
}

/** One readiness row. Only features that exist this milestone get a row (#1009). */
export interface ReadinessRow {
  key: string
  title: string
  state: 'ok' | 'warn' | 'todo'
  detail: string
  actionLabel: string | null
  actionPath: string | null
}

export interface OverviewView {
  planId: string
  myRole: PlanRole
  /** The reader's own callsign on this side, for the E03 "signed in as …" line. Null for staff. */
  myCallsign: string | null
  facts: OverviewFacts
  counts: OverviewCounts
  leaders: OverviewLeader[]
  leaderTotal: number
  activity: OverviewActivity[]
  readiness: ReadinessRow[]
  /** False until Send to Tracking (a later milestone) exists, so the panel shows no live send button. */
  sendAvailable: boolean
  /** "sending" or "stopped" while a send of this side is live (#1052); G04 draws it under the side's name. */
  sendState?: 'sending' | 'stopped' | null
}

/** The staff table on Faction settings, S03 (#1010). */
export interface StaffMember {
  accountId: string
  displayName: string | null
  email: string
  role: 'owner' | 'coLeader'
  emailConfirmed: boolean
  addedAt: string
}

export interface PendingInvite {
  id: string
  email: string
  createdAt: string
  expiresAt: string
}

/** A co-leader asking to take the side over (#1011, S03). */
export interface TakeoverView {
  isOpen: boolean
  requestedBy: string | null
  autoApproveAt: string | null
  /** True when the open request is the reader's own. */
  isMine: boolean
}

export interface StaffView {
  /** The short name, for the headings: "Raven's leaders". */
  shortName: string
  staff: StaffMember[]
  invites: PendingInvite[]
}

/** The co-leader invitation page, A05 (#1010). */
export interface InvitePageView {
  invitedBy: string
  sideName: string
  shortName: string
  eventName: string
  startsOn: string | null
  endsOn: string | null
  fieldName: string | null
  email: string
  expiresAt: string
}

export interface MyPlans {
  lead: PlanSummary[]
  helpPlan: PlanSummary[]
  playIn: PlanSummary[]
}

/**
 * A roster row naming this person's confirmed address that nobody holds yet. An invitation, not a
 * membership: they are not on the plan and are not emailed until they accept.
 *
 * Confirming an address used to claim every matching row on every plan, so anybody who pasted a list of
 * scraped addresses into a roster collected those people the moment they confirmed for an unrelated
 * reason. Now only the plan they arrived through claims a row, and the rest come here.
 */
export interface PendingInvitation {
  eventPlayerId: string
  planId: string
  eventName: string
  sideName: string
  playerName: string
  /** The leader's display name, or "a leader". Never their email address. */
  invitedBy: string
  /** So everything from one sender can be turned down at once. */
  invitedByAccountId: string | null
  startsOn: string | null
}

/**
 * `total` can exceed `items.length`: one sender may only fill a few places in the list, so somebody
 * making plan after plan cannot bury a real invitation under their own.
 */
export interface PendingInvitations {
  items: PendingInvitation[]
  total: number
  shown: number
}

/** One part of a send, G04's rows. */
export interface SendStepView {
  key: string
  title: string
  state: 'pending' | 'running' | 'done' | 'skipped' | 'failed'
  detail: string | null
  error: string | null
}

/** A scheduled send, as G02b shows it. The time is worked out on the server, so a moved event date shows at once. */
export interface SendScheduleView {
  dueAt: string | null
  dueLabel: string | null
  followsDate: boolean
  zone: string | null
  holdReason: string | null
  /** The failed check row (`tileTest`), or `sender` when the sender's Tracking access is missing. */
  holdRow: string | null
  holdAt: string | null
  remindPlayers: boolean
  scheduledBy: string
}

/** A send of a side to Tracking, as G04 shows it (#1051, #1052). */
export interface SendJobView {
  id: string
  state: 'scheduled' | 'queued' | 'running' | 'stopped' | 'done'
  /** Set while the send waits for its time (G02b). */
  schedule?: SendScheduleView | null
  /** The caller started it. Only the sender may retry: the send runs as them. */
  mine: boolean
  canRetry: boolean
  /** 'send' is the first send; 'update' is "Send changes" after it (#1290). The words differ: an update has no invite or first order waiting. */
  kind: 'send' | 'update'
  /** A stopped update the caller (its sender or the faction leader) may drop. */
  canDrop: boolean
  senderName: string
  error: string | null
  steps: SendStepView[]
  log: { at: string; text: string }[]
  createdAt: string
  finishedAt: string | null
  /** Players who have their email. The last part can stop after some mails went out (#1274). */
  emailed: number
}

/** G03 (#1056): the side in Tracking. Only counts Tracking really has; `gameDay` is null before game day. */
export interface TrackingStatusView {
  sent: boolean
  stateWord: string | null
  sideName: string
  sentAt: string | null
  gameName: string | null
  startsAt: string | null
  timeZone: string | null
  gameState: string | null
  /** `unavailable` when Tracking could not be read: then every number from Tracking is null. */
  read: 'ok' | 'unavailable'
  readProblem: string | null
  inTracking: number | null
  emailed: number
  notConfirmed: number
  gameDay: { checkedIn: number; total: number } | null
  /** The code itself is never here: Tracking lists only a hint. */
  walkUp: { hint: string | null; joinUrl: string | null; maxUses: number; uses: number; expiresAt: string; usable: boolean } | null
  pending: { kind: 'schedule' | 'roster' | 'units' | 'map' | 'briefing'; count: number }[]
  players: { playerId: string; name: string; callsign: string | null; email: 'sent' | 'failed'; emailedAt: string | null }[]
  /** Who runs Tracking on this side (#1207). */
  runners: TrackingRunnersSetting
  /** Squads with a tracker. Null when every player runs Tracking: those sides keep the per-player counts. */
  coverage: TrackingCoverage | null
  /** True after a withdraw. The game has ended, so "Review and send" is hidden and the server refuses an update (M1d M1, #1289). */
  planEnded?: boolean
  /** The game in Tracking, for "Open in Tracking" (#1372). Null before the send. */
  trackingEventId?: string | null
}

export type TrackingRunnersSetting = 'everyPlayer' | 'onePerSquad' | 'leadersOnly'

export interface SquadCoverageRow {
  squadId: string; squad: string; platoon: string; covered: boolean; trackers: number; leader: string | null
  /** The squad leader's Planning player, for a resend. Null when the squad has no leader. */
  leaderPlayerId: string | null
  /** People with an email, for "mark a tracker". */
  members: { playerId: string; name: string; isTracker: boolean; isLeader: boolean }[]
}

export interface TrackingCoverage {
  setting: TrackingRunnersSetting
  /** `tracking` when matched to Tracking's own roster; `roster` when Tracking could not be read. */
  basis: 'tracking' | 'roster'
  covered: number
  total: number
  squads: SquadCoverageRow[]
}

export interface TrackingRunnersView {
  setting: TrackingRunnersSetting
  marked: { playerId: string; name: string; callsign: string | null; squad: string | null }[]
  /** Squads and the confirmed people a leader can mark in each (G01 "mark a tracker"). Null when every player runs Tracking. */
  coverage: TrackingCoverage | null
}

/** G05 (#1069). Before game day `gameDay` is false and there are no rows and no counts (null, not zero). */
export interface GameDayRow {
  playerId: string | null
  name: string
  detail: string | null
  callsign: string
  unit: string | null
  state: 'noAccount' | 'notCheckedIn' | 'checkedIn'
  /** T4 (path B): when a marshal marked the player at the gate. Null unless Tracking's /meta lists members.gateScan. */
  gateScannedAt?: string | null
}
export interface GameDayView {
  sent: boolean
  gameDay: boolean
  sideName: string
  day: string | null
  gateOpensAt: string | null
  timeZone: string | null
  gameName: string | null
  gameState: string | null
  read: 'ok' | 'unavailable'
  readProblem: string | null
  checkedIn: number | null
  notCheckedIn: number | null
  walkUps: number | null
  total: number | null
  rows: GameDayRow[]
  runners: TrackingRunnersSetting
  /** Squads with a tracker in the game. Null when every player runs Tracking (then `rows` is the list). */
  coverage: TrackingCoverage | null
  /** True only when Tracking's /meta lists members.gateScan. Then the page shows who passed the gate. */
  gateScan?: boolean
  throughGate?: number | null
  /** The game in Tracking, for "Open in Tracking" (#1372). Null before the send. */
  trackingEventId?: string | null
}

/** One line of G06's list (#1064). `sendable` is false for a change Tracking cannot take yet: shown greyed, not counted. */
export interface SendChange {
  key: string
  kind: string
  title: string
  detail: string
  sendable: boolean
  tag: string | null
}

/** G06 (#1064): what changed since the last send, and who holds the send lock. `hasBaseline` is false before the first send. */
export interface SendChangesView {
  hasBaseline: boolean
  since: string | null
  side: string
  count: number
  changes: SendChange[]
  lock: { by: string; mine: boolean; state: string } | null
}

/** G06 (#1065): a move Planning wants for a player who was moved in Tracking since the last send. Held until a leader chooses. */
export interface RosterConflict {
  key: string
  email: string
  callsign: string
  planningUnit: string
  trackingUnit: string
  title: string
  detail: string
}

export interface UpdateReview {
  available: boolean
  reason: string | null
  conflicts: RosterConflict[]
}

// ── Briefing (B01, #1023) ────────────────────────────────────────────────────

/** Who can read a section once it is published. `coLeaders` never goes to Tracking. */
export type BriefingAudience = 'everyone' | 'leaders' | 'coLeaders'

export interface BriefingAttachment {
  id: string
  infoSectionId: string
  friendlyName: string
  contentType: string
  fileSizeBytes: number
}

/** Who has a section open. `mine` is true for the caller's own editor. */
export interface BriefingLock {
  name: string
  at: string
  mine: boolean
}

export interface BriefingSection {
  id: string
  factionPlanId: string
  title: string
  bodyMarkdown: string
  order: number
  attachments: BriefingAttachment[]
  audience: BriefingAudience
  inTracking: boolean
  /** Null while the section has never been published. */
  publishedAt: string | null
  publishedBy: string | null
  /** The draft differs from what players read. Only staff are told. */
  hasUnpublishedChanges: boolean
  /** Only staff see this. */
  lock: BriefingLock | null
}

/** The Danger zone (#1068, board S04): what withdraw and delete would do, from `GET /plans/:id/withdraw`. */
export interface WithdrawView {
  side: string
  eventName: string
  /** `notSent`, `inTracking` or `ended`. */
  state: 'notSent' | 'inTracking' | 'ended'
  players: number
  /** How many addresses "email the side" reaches. */
  emails: number
  canWithdraw: boolean
  isOwner: boolean
  canDelete: boolean
  deleteBlockedReason: string | null
  subject: string
  message: string
  /** When Planning deletes this ended plan (#1128): 12 months after its end date, or after the last Keep. Null with no dates. */
  deletesAt?: string | null
  /** The server offers Keep from the warning on (#1128). */
  keepOffered?: boolean
}

/** `POST /plans/:id/keep` (#1128): the new deletion date. */
export interface KeepResult {
  deletesAt: string | null
}

export interface WithdrawResult {
  gameEnded: boolean
  orderPosted: boolean
  linkClosed: boolean
  emailed: number
  emailProblem: string | null
  tokensQueued: number
}

/** The field page, K00 (#1087). */
export type FieldRole = 'owner' | 'staff'
export interface MyField { id: string; name: string; location: string | null; role: FieldRole }
export interface FieldStaffRow { accountId: string; name: string; role: FieldRole }
export interface FieldEvent {
  planId: string
  eventName: string
  startsOn: string | null
  status: 'draft' | 'signUpOpen' | 'inTracking' | 'ended'
  players: number
  cap: number | null
  canOpen: boolean
  /** The field event of two sides (#1088). The line opens its event page, K02 (#1089). */
  eventId?: string | null
}
export interface FieldView {
  id: string
  name: string
  location: string | null
  role: FieldRole
  map: { boundary: { coordinates: [number, number][][] }; points: number; basemap: string } | null
  fpsLimits: string | null
  eyeProtection: string | null
  waiverUrl: string | null
  staff: FieldStaffRow[]
  events: FieldEvent[]
}

/** K01 (#1088): last year's event, as "Copy last year's event" lists it. Times are "HH:mm:ss". */
export interface FieldEventSource {
  id: string
  name: string
  startsOn: string
  startsAtTime: string | null
  endsAtTime: string | null
  timeZone: string | null
  players: number
  sides: { name: string; cap: number | null }[]
  questions: string[]
  suggestedName: string
}
export interface FieldEventMade { id: string; name: string; planIds: string[]; emailPastPlayersOnPublish: boolean }

/** K02, the event page (#1089). Counts only: each side's own pages hold the text. */
export type SideSendState = 'notSent' | 'scheduled' | 'sending' | 'stopped' | 'inTracking'
export interface EventSide {
  planId: string
  name: string
  color: string | null
  cap: number | null
  players: number
  notInSquad: number
  send: SideSendState
  squads: { id: string; name: string; players: number }[]
}
export interface FieldEventPage {
  id: string
  fieldId: string | null
  fieldName: string | null
  name: string
  startsOn: string
  startsAtTime: string | null
  endsAtTime: string | null
  timeZone: string | null
  copiedFrom: string | null
  imported: number
  walkUpsLastYear: number | null
  friendGroups: number
  sides: EventSide[]
  briefing: { sections: number; published: number; copied: boolean }
  map: { hasAo: boolean; points: number }
  radioNets: number
  /** When the organizer published sign-up (K03), or null: the sign-up page is a 404 until then. */
  signUpPublishedAt: string | null
}
export interface BalanceDone { event: FieldEventPage; groups: number; moved: number; pairs: boolean }
