import { Link, useParams } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { ChevronRight } from 'lucide-react'
import { get, type MyAssignment, type UnitPlatoon, type UnitPlayer, type UnitSquad, type UnitsHierarchy } from '@/lib/api'
import { Note } from '@/components/ui'
import { usePlan } from '@/hooks/usePlan'
import { SQUAD_SIZE } from '@/lib/units'
import { cn } from '@/lib/utils'

/*
 * Board H03 (#1021): the Units page for a unit leader. It SHOWS the units and edits nothing.
 *
 * "Cannot edit" is not only a missing button. This page has no drag handles, no Move to menu and no
 * add, rename or delete control, and the API refuses every one of those calls for a unit leader with a
 * 403 (HierarchyTests.Unit_leaders_can_read_the_units_but_cannot_rename_or_delete_them). A leader who
 * wants a change asks with a change request, which the banner links to.
 *
 * The leader's own platoon is open, because that is the page they came for. Every other unit is a
 * collapsed row with its counts, so a 5-platoon side does not push the leader's squads off the screen.
 */

const isRole = (p: UnitPlayer, unitRole: 'SquadLeader' | 'PlatoonLeader') => p.unitRole === unitRole

function SquadBlock({ squad }: { squad: UnitSquad }) {
  const count = squad.players.length
  const full = count >= SQUAD_SIZE
  return (
    <div className="rounded-control border border-line bg-raised/40 p-3" data-testid={`squad-${squad.id}`}>
      <header className="flex items-center justify-between">
        <h3 className="text-[14px] font-semibold text-fg">{squad.name}</h3>
        <span className="flex items-center gap-1.5 text-[12px]">
          {full && <span className="font-bold uppercase text-warn" data-testid={`squad-full-${squad.id}`}>full</span>}
          <span className={cn('tabular-nums', full ? 'font-semibold text-warn' : 'text-muted')}>
            {count}/{SQUAD_SIZE}
          </span>
        </span>
      </header>
      {count === 0 ? (
        <p className="mt-2 text-[12.5px] text-muted">No players yet.</p>
      ) : (
        <ul className="mt-2 divide-y divide-line">
          {squad.players.map((p) => (
            <li key={p.id} className="flex items-center gap-3 py-1.5">
              <span className="w-20 shrink-0 font-mono text-[12px] font-semibold uppercase tracking-wide text-fg">{p.callsign ?? '—'}</span>
              <span className="min-w-0 flex-1 truncate text-[13px] text-muted">{p.name}</span>
              {isRole(p, 'SquadLeader') && (
                <span className="rounded-tag bg-ok/15 px-1 text-[10px] font-bold uppercase text-ok">SL</span>
              )}
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}

function leaderOf(platoon: UnitPlatoon): UnitPlayer | undefined {
  return [...platoon.hqPlayers, ...platoon.squads.flatMap((s) => s.players)].find((p) => isRole(p, 'PlatoonLeader'))
}

function playersIn(platoon: UnitPlatoon): number {
  return platoon.hqPlayers.length + platoon.squads.reduce((n, s) => n + s.players.length, 0)
}

/** A collapsed row for a unit that is not the reader's own; the <details> opens to its squads. */
function OtherUnit({ platoon }: { platoon: UnitPlatoon }) {
  const leader = leaderOf(platoon)
  const squads = platoon.squads.length
  return (
    <details className="group rounded-control border border-line" data-testid={`other-${platoon.id}`}>
      <summary className="flex cursor-pointer list-none items-center gap-3 px-4 py-3 [&::-webkit-details-marker]:hidden">
        <ChevronRight size={16} className="shrink-0 text-muted transition-transform group-open:rotate-90" aria-hidden />
        <span className="min-w-0">
          <span className="block text-[14px] font-semibold text-fg">{platoon.name}</span>
          <span className="block text-[12.5px] text-muted">
            {platoon.isCommandElement
              ? `${platoon.hqPlayers.map((p) => p.callsign ?? p.name).join(', ') || 'no one yet'} · ${playersIn(platoon)} players`
              : `${leader ? `Leader ${leader.callsign ?? leader.name}` : 'no leader yet'} · ${playersIn(platoon)} players · ${squads} ${squads === 1 ? 'squad' : 'squads'}`}
          </span>
        </span>
      </summary>
      {platoon.squads.length > 0 && (
        <div className="grid grid-cols-1 gap-3 px-4 pb-4 md:grid-cols-2 xl:grid-cols-3">
          {platoon.squads.map((s) => <SquadBlock key={s.id} squad={s} />)}
        </div>
      )}
    </details>
  )
}

export function UnitsViewOnly() {
  const { planId = '' } = useParams()
  const plan = usePlan()
  const units = useQuery({ queryKey: ['units-view', planId], queryFn: () => get<UnitsHierarchy>(`/plans/${planId}/units`) })
  const me = useQuery({ queryKey: ['my-assignment', planId], queryFn: () => get<MyAssignment>(`/plans/${planId}/my-assignment`) })

  if (units.isError) return <p className="p-6 text-sm text-err" data-testid="units-error">The units could not be loaded.</p>
  if (!units.data || me.isPending) return <p className="p-6 text-sm text-muted">Loading the units…</p>

  const tree = units.data
  const mine = tree.platoons.find((p) => p.id === me.data?.platoon?.id && !p.isCommandElement) ?? null
  const others = tree.platoons.filter((p) => p !== mine)
  const owner = plan.leaders.find((l) => l.roleLabel === 'Faction leader')
  const ownerName = owner?.callsign ?? 'The faction leader'

  const lead =
    plan.myRole === 'platoonLeader' && mine ? `You lead ${mine.name}.`
    : plan.myRole === 'squadLeader' && me.data?.squad ? `You lead ${me.data.squad.name}.`
    : ''

  return (
    <div className="p-6" data-testid="units-view-only">
      <h1 className="text-2xl font-bold text-fg">Units</h1>

      <Note tone="info" className="mt-3">
        <span data-testid="view-only-note">
          View only. {lead} {ownerName} and the co-leaders change assignments; players ask with a{' '}
          <Link to={`/plans/${planId}/request-change`} className="text-link underline">change request</Link>.
        </span>
      </Note>

      {mine && (
        <section className="mt-6" data-testid="my-platoon">
          <h2 className="text-[16px] font-bold text-fg">{mine.name} · your platoon</h2>
          <p className="text-[13px] text-muted">
            {leaderOf(mine) ? `Leader ${leaderOf(mine)?.callsign ?? leaderOf(mine)?.name}` : 'No leader yet'}
            {leaderOf(mine) && leaderOf(mine)?.callsign === plan.myCallsign ? ' (you)' : ''}
          </p>
          <div className="mt-3 grid grid-cols-1 gap-3 md:grid-cols-2 xl:grid-cols-3">
            {mine.squads.map((s) => <SquadBlock key={s.id} squad={s} />)}
          </div>
        </section>
      )}

      {others.length > 0 && (
        <section className="mt-8">
          <h2 className="text-[16px] font-bold text-fg">{mine ? 'Other units' : 'Units'}</h2>
          <div className="mt-3 space-y-2">
            {others.map((p) => <OtherUnit key={p.id} platoon={p} />)}
          </div>
        </section>
      )}

      <p className="mt-8 text-[13px] text-muted">Only {plan.facts.shortName} is planned here.</p>
    </div>
  )
}
