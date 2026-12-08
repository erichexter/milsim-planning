import { useCallback, useEffect, useState } from 'react'
import { useNavigate, useParams } from 'react-router'
import { get, post, del, API_BASE } from '../lib/api'
import { usePlan } from '@/hooks/usePlan'

type RosterRow = {
  id: string
  name: string
  email: string | null
  callsign: string | null
  team: string | null
  platoon: string | null
  squad: string | null
  unitRole: string
  emailConfirmed: boolean
  joinedByLink: boolean
  status: string | null
}

type RosterCounts = {
  all: number
  /** Holding a place (OnTheSide or Offered): the same count as the overview and Recruiting (#1229). */
  onTheSide: number
  notAssigned: number
  emailNotConfirmed: number
  joinedByLink: number
  waitingApproval: number
  waitlisted: number
}

type RosterPage = {
  players: RosterRow[]
  counts: RosterCounts
  matching: number
  page: number
  perPage: number
  showsEmails: boolean
}

/* The tabs, and the counts they carry, come straight off board R01. */
const TABS = [
  { key: '', label: 'All', count: (c: RosterCounts) => c.all },
  { key: 'notAssigned', label: 'Not assigned', count: (c: RosterCounts) => c.notAssigned },
  { key: 'emailNotConfirmed', label: 'Email not confirmed', count: (c: RosterCounts) => c.emailNotConfirmed },
  { key: 'joinedByLink', label: 'Joined by link', count: (c: RosterCounts) => c.joinedByLink },
  { key: 'waitingApproval', label: 'Waiting approval', count: (c: RosterCounts) => c.waitingApproval },
] as const

/* R06 shows an avatar, so the initials come from the callsign a player is known by,
 * and fall back to their name when they have none yet. */
function initialsOf(row: RosterRow): string {
  return (row.callsign ?? row.name).slice(0, 2).toUpperCase()
}

const ROLE_LABELS: Record<string, string> = {
  FactionLeader: 'Faction leader',
  CoLeader: 'Co-leader',
  PlatoonLeader: 'Platoon leader',
  SquadLeader: 'Squad leader',
  Player: 'Player',
}

function roleLabel(unitRole: string): string {
  return ROLE_LABELS[unitRole] ?? unitRole
}

/* R01 column sort (#1082, Review 2 Minor 24). The keys are the server's: the roster comes 50 to a
 * page, so the server sorts the whole side and the page only says which column. */
type SortKey = 'player' | 'callsign' | 'team' | 'unit' | 'role' | 'email'
type Sort = { key: SortKey; dir: 'asc' | 'desc' }

const COLUMNS: { key: SortKey; label: string }[] = [
  { key: 'player', label: 'Player' },
  { key: 'callsign', label: 'Callsign' },
  { key: 'team', label: 'Team' },
  { key: 'unit', label: 'Unit' },
  { key: 'role', label: 'Role' },
  { key: 'email', label: 'Email' },
]

function unitOf(row: RosterRow): string | null {
  if (row.platoon && row.squad) return `${row.platoon} · ${row.squad}`
  return row.platoon ?? row.squad
}

export function RosterPage() {
  const { planId = '' } = useParams()
  const navigate = useNavigate()
  const { myRole } = usePlan()
  /* The email column sorts on confirmed or not, and only staff see that state. The server refuses
   * the sort to anyone else, so the header is not a button for them: a button that does nothing
   * reads as broken. */
  const sortsEmail = myRole === 'owner' || myRole === 'coLeader'
  const [sort, setSort] = useState<Sort>({ key: 'player', dir: 'asc' })
  const [data, setData] = useState<RosterPage | null>(null)
  const [tab, setTab] = useState('')
  const [search, setSearch] = useState('')
  const [busy, setBusy] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)

  const load = useCallback(async () => {
    const q = new URLSearchParams()
    if (tab) q.set('tab', tab)
    if (search.trim()) q.set('search', search.trim())
    if (sort.key !== 'player') q.set('sort', sort.key)
    if (sort.dir === 'desc') q.set('dir', 'desc')
    const suffix = q.toString() ? `?${q}` : ''
    setData(await get<RosterPage>(`/plans/${planId}/roster${suffix}`))
  }, [planId, tab, search, sort])

  useEffect(() => {
    load().catch((e: unknown) => { setError(e instanceof Error ? e.message : 'Could not load the roster.') })
  }, [load])

  /* The first click on a column sorts it A to Z, the next one Z to A. */
  function sortBy(key: SortKey) {
    setSort((s) => (s.key === key ? { key, dir: s.dir === 'asc' ? 'desc' : 'asc' } : { key, dir: 'asc' }))
  }

  async function decide(row: RosterRow, approve: boolean) {
    setBusy(row.id)
    setError(null)
    try {
      const path = `/plans/${planId}/recruiting/approvals/${row.id}`
      await (approve ? post<void>(path) : del<void>(path))
      await load()
    } catch (e: unknown) {
      setError(e instanceof Error ? e.message : 'That did not work.')
    } finally {
      setBusy(null)
    }
  }

  if (error && !data) return <p className="p-6 text-sm text-danger">{error}</p>
  if (!data) return <p className="p-6 text-sm text-muted">Loading the roster…</p>

  const { counts, players, showsEmails } = data

  /* R02, the empty state. The copy is quoted from the X02 board through #1007, not written
   * from memory: a leader who has just made a plan reads this before anything else. */
  const isEmpty = counts.all === 0

  return (
    <div className="p-6 max-w-6xl mx-auto">
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="text-2xl font-bold text-fg">Roster</h1>
          {!isEmpty && (
            <p className="mt-1 text-sm text-muted">
              {counts.onTheSide} on the side · {counts.notAssigned} not in a squad ·{' '}
              {counts.emailNotConfirmed} emails not confirmed.
              {showsEmails && ' Emails are shown to co-leaders and unit leaders only.'}
            </p>
          )}
        </div>
        {!isEmpty && (
          <div className="flex flex-wrap items-center gap-2">
            <button
              type="button"
              data-testid="start-import"
              onClick={() => { void navigate(`/plans/${planId}/roster/import`) }}
              className="rounded-chip bg-button px-3 py-2 text-sm font-medium text-ink"
            >
              Paste or import
            </button>
            {showsEmails && (
              <a
                href={`${API_BASE}/plans/${planId}/roster/export.csv`}
                className="rounded-chip border border-line px-3 py-2 text-sm text-fg hover:bg-raised"
                data-testid="export-csv"
              >
                Export CSV
              </a>
            )}
          </div>
        )}
      </header>

      {isEmpty ? (
        <div className="mt-10 rounded-control border border-line bg-raised p-10 text-center" data-testid="roster-empty">
          <h2 className="text-lg font-semibold text-fg">No players yet</h2>
          <p className="mx-auto mt-2 max-w-xl text-sm text-muted">
            Upload the ticket export, paste names from Facebook or a group chat, or share the
            Raven link.
          </p>
          <button
            type="button"
            data-testid="start-import"
            onClick={() => { void navigate(`/plans/${planId}/roster/import`) }}
            className="mt-6 rounded-chip bg-button px-4 py-2 text-sm font-medium text-ink"
          >
            Paste or import
          </button>
        </div>
      ) : (
        <>
          <nav className="mt-6 flex flex-wrap gap-x-6 gap-y-2 border-b border-line" aria-label="Roster filters">
            {TABS.map((t) => (
              <button
                key={t.key || 'all'}
                type="button"
                onClick={() => { setTab(t.key) }}
                data-testid={`tab-${t.key || 'all'}`}
                className={
                  tab === t.key
                    ? 'border-b-2 border-button pb-2 text-sm font-medium text-fg'
                    : 'border-b-2 border-transparent pb-2 text-sm text-muted hover:text-fg'
                }
              >
                {t.label} <span className="ml-1 text-xs text-muted">{t.count(counts)}</span>
              </button>
            ))}
          </nav>

          <input
            type="search"
            value={search}
            onChange={(e) => { setSearch(e.target.value) }}
            placeholder={showsEmails ? 'Search name, callsign, email, team' : 'Search name, callsign, team'}
            className="mt-4 w-full rounded-chip border border-line bg-raised px-3 py-2 text-sm text-fg"
            data-testid="roster-search"
          />

          {error && <p className="mt-3 text-sm text-danger">{error}</p>}

          {/* R01, desktop. The table is the desktop board and it is hidden on a phone,
              because R06 is not this table made narrow: it is a different list. */}
          <div className="mt-4 hidden overflow-x-auto rounded-control border border-line sm:block">
            <table className="w-full text-left text-sm">
              <thead className="bg-raised text-xs uppercase tracking-wide text-muted">
                <tr>
                  {COLUMNS.map((c) => {
                    const active = sort.key === c.key
                    return (
                      <th
                        key={c.key}
                        className="px-4 py-3 font-medium"
                        aria-sort={active ? (sort.dir === 'asc' ? 'ascending' : 'descending') : undefined}
                      >
                        {c.key === 'email' && !sortsEmail ? (
                          c.label
                        ) : (
                          <button
                            type="button"
                            onClick={() => { sortBy(c.key) }}
                            data-testid={`sort-${c.key}`}
                            className={`inline-flex items-center gap-1 uppercase tracking-wide hover:text-fg ${active ? 'text-fg' : ''}`}
                          >
                            {c.label}
                            {active && <span aria-hidden="true">{sort.dir === 'asc' ? '↑' : '↓'}</span>}
                          </button>
                        )}
                      </th>
                    )
                  })}
                  <th className="px-4 py-3 font-medium"> </th>
                </tr>
              </thead>
              <tbody data-testid="roster-rows">
                {players.map((row) => (
                  <tr key={row.id} className="border-t border-line">
                    <td className="px-4 py-3">
                      <div className="font-medium text-fg">{row.name}</div>
                      {showsEmails && row.email && (
                        <div className="text-xs text-muted">{row.email}</div>
                      )}
                    </td>
                    <td className="px-4 py-3 font-mono text-xs text-fg">{row.callsign ?? '—'}</td>
                    <td className="px-4 py-3 text-muted">{row.team ?? '—'}</td>
                    <td className="px-4 py-3">
                      {unitOf(row) ?? <span className="text-warn">Not assigned</span>}
                    </td>
                    <td className="px-4 py-3 text-muted">{roleLabel(row.unitRole)}</td>
                    <td className="px-4 py-3">
                      {row.emailConfirmed ? (
                        <span className="text-xs font-medium uppercase text-ok">Confirmed</span>
                      ) : (
                        <span className="text-xs font-medium uppercase text-warn" data-testid="not-confirmed">
                          Not confirmed
                        </span>
                      )}
                    </td>
                    <td className="px-4 py-3 text-right">
                      {row.status === 'WaitingForApproval' && (
                        <span className="flex justify-end gap-2">
                          <button
                            type="button"
                            disabled={busy === row.id}
                            onClick={() => void decide(row, true)}
                            data-testid={`approve-${row.id}`}
                            className="rounded-chip bg-button px-3 py-1 text-xs font-medium text-ink disabled:opacity-50"
                          >
                            Approve
                          </button>
                          <button
                            type="button"
                            disabled={busy === row.id}
                            onClick={() => void decide(row, false)}
                            data-testid={`decline-${row.id}`}
                            className="rounded-chip border border-line px-3 py-1 text-xs text-fg disabled:opacity-50"
                          >
                            Decline
                          </button>
                        </span>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          {/* R06, the phone. Callsign first, then the name, then unit and role on one line.
              A leader on the field reads down a list; they do not scroll a table sideways. */}
          <ul className="mt-2 sm:hidden" data-testid="roster-rows-mobile">
            {players.map((row) => (
              <li key={row.id} className="flex items-center gap-3 border-b border-line py-3">
                <span className="flex size-9 shrink-0 items-center justify-center rounded-full bg-avatar-bg text-xs font-semibold text-ok">
                  {initialsOf(row)}
                </span>
                <span className="min-w-0 flex-1">
                  <span className="flex flex-wrap items-baseline gap-x-2">
                    <span className="font-mono text-sm font-semibold tracking-wide text-fg">
                      {row.callsign ?? row.name}
                    </span>
                    {row.callsign && <span className="text-sm text-muted">{row.name}</span>}
                  </span>
                  <span className="mt-0.5 block text-xs">
                    {unitOf(row) ? (
                      <span className="text-muted">{unitOf(row)} · {roleLabel(row.unitRole)}</span>
                    ) : (
                      <span className="text-warn">Not assigned · {roleLabel(row.unitRole)}</span>
                    )}
                  </span>
                  {!row.emailConfirmed && (
                    <span className="mt-0.5 block text-xs font-medium uppercase text-warn">
                      Not confirmed
                    </span>
                  )}
                  {row.status === 'WaitingForApproval' && (
                    <span className="mt-2 flex gap-2">
                      <button
                        type="button"
                        disabled={busy === row.id}
                        onClick={() => void decide(row, true)}
                        data-testid={`approve-m-${row.id}`}
                        className="rounded-chip bg-button px-3 py-1 text-xs font-medium text-ink disabled:opacity-50"
                      >
                        Approve
                      </button>
                      <button
                        type="button"
                        disabled={busy === row.id}
                        onClick={() => void decide(row, false)}
                        className="rounded-chip border border-line px-3 py-1 text-xs text-fg disabled:opacity-50"
                      >
                        Decline
                      </button>
                    </span>
                  )}
                </span>
              </li>
            ))}
          </ul>

          {players.length === 0 && (
            <p className="mt-4 text-sm text-muted" data-testid="no-matches">
              No players match this filter.
            </p>
          )}
        </>
      )}
    </div>
  )
}
