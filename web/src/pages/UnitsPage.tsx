import { useCallback, useEffect, useState } from 'react'
import { useParams } from 'react-router'
import { ChevronDown, GripVertical, Plus } from 'lucide-react'
import {
  get,
  put,
  patch,
  post,
  del,
  ApiError,
  type UnitsHierarchy,
  type UnitPlatoon,
  type UnitSquad,
  type UnitPlayer,
} from '@/lib/api'
import { usePlan } from '@/hooks/usePlan'
import { cn } from '@/lib/utils'
import { SQUAD_SIZE } from '@/lib/units'
import { UnitsViewOnly } from './UnitsViewOnly'

/*
 * Board H01, the Units builder (#1020). A faction leader drags players into squads, or selects
 * several and uses "Move to". Create, rename and delete platoons and squads; a move or a structure
 * change goes through the same API the assistant's set_units / move_player tools use (#1022), so the
 * web and the assistant cannot drift.
 *
 * This page EDITS, so the route guards it with RequireStaff. The view-only unit-leader screen (H03)
 * is #1021.
 */

type Dest =
  | { kind: 'squad'; id: string }
  | { kind: 'platoon'; id: string }
  | { kind: 'none' }

type UnitRoleChoice = 'player' | 'squadLeader' | 'platoonLeader'

const playersOfSquad = (s: UnitSquad) => s.players.length

/*
 * The platoon picker (#1081, Review 2 Minor 24). The board drew the platoons side by side with
 * "Scroll right: 3 more platoons". That does not scale: a 300-player side has 10 platoons, and a
 * sideways scroll hides most of them. From three field platoons the page shows a picker instead, so
 * the leader works on one platoon at a time (or all of them, stacked). Two platoons fit side by side,
 * as the board draws them, so they need no picker.
 */
const PICKER_FROM = 3

/** Players in the platoon (its HQ and its squads) and the places it has, for "27/30". */
function platoonFill(platoon: UnitPlatoon): { filled: number; cap: number } {
  const filled = platoon.squads.reduce((n, s) => n + s.players.length, 0) + platoon.hqPlayers.length
  return { filled, cap: platoon.squads.length * SQUAD_SIZE || SQUAD_SIZE }
}

function countAll(tree: UnitsHierarchy): { players: number; platoons: number; squads: number } {
  let players = tree.unassignedPlayers.length
  let squads = 0
  let platoons = 0
  for (const p of tree.platoons) {
    if (!p.isCommandElement) platoons += 1
    players += p.hqPlayers.length
    for (const s of p.squads) {
      squads += 1
      players += s.players.length
    }
  }
  return { players, platoons, squads }
}

/** The callsign a player is known by, with the name beside it, like the board rows. */
function PlayerLabel({ player }: { player: UnitPlayer }) {
  return (
    <>
      <span className="font-mono text-[12px] font-semibold uppercase tracking-wide text-fg">
        {player.callsign ?? '—'}
      </span>
      <span className="truncate text-[13px] text-muted">{player.name}</span>
    </>
  )
}

/**
 * H01 for the faction leader and co-leaders, H03 for everyone else on the side. The overview already
 * told us the reader's role, so a unit leader never sees the builder flash first. The API enforces
 * the same line: it answers a unit leader's edit with 403 whatever this page shows.
 */
export function UnitsPage() {
  const plan = usePlan()
  const staff = plan.myRole === 'owner' || plan.myRole === 'coLeader'
  return staff ? <UnitsBuilder /> : <UnitsViewOnly />
}

function UnitsBuilder() {
  const { planId = '' } = useParams()
  const plan = usePlan()
  const [tree, setTree] = useState<UnitsHierarchy | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [filter, setFilter] = useState('')
  const [selected, setSelected] = useState<Set<string>>(new Set())
  const [menuFor, setMenuFor] = useState<string | null>(null)
  const [dragging, setDragging] = useState(false)
  const [shownPlatoon, setShownPlatoon] = useState<string>('all')

  const load = useCallback(async () => {
    setTree(await get<UnitsHierarchy>(`/plans/${planId}/units`))
  }, [planId])

  useEffect(() => {
    load().catch((e: unknown) => { setError(e instanceof Error ? e.message : 'The units could not be loaded.') })
  }, [load])

  /** The ids a move acts on: the whole selection when the player is in it, else just that one. */
  const idsFor = useCallback((playerId: string): string[] => {
    return selected.has(playerId) && selected.size > 0 ? [...selected] : [playerId]
  }, [selected])

  const move = useCallback(async (ids: string[], dest: Dest) => {
    if (ids.length === 0) return
    setBusy(true)
    setError(null)
    try {
      if (ids.length > 1 && dest.kind !== 'none') {
        // The documented multi-move: one activity line and one pass (HierarchyService.BulkAssignAsync).
        await post(`/plans/${planId}/players/bulk-assign`, {
          playerIds: ids,
          destination: `${dest.kind}:${dest.id}`,
        })
      } else {
        for (const pid of ids) {
          if (dest.kind === 'squad') await put(`/plans/${planId}/players/${pid}/squad`, { squadId: dest.id })
          else if (dest.kind === 'platoon') await put(`/plans/${planId}/players/${pid}/platoon`, { platoonId: dest.id })
          // "Not assigned" clears both the platoon and the squad; squad:null alone would strand an HQ player.
          else await put(`/plans/${planId}/players/${pid}/platoon`, { platoonId: null })
        }
      }
      setSelected(new Set())
      setMenuFor(null)
      await load()
    } catch (e: unknown) {
      setError(e instanceof Error ? e.message : 'That move did not work.')
    } finally {
      setBusy(false)
    }
  }, [planId, load])

  const toggleSelect = useCallback((playerId: string, additive: boolean) => {
    setSelected((prev) => {
      const next = additive ? new Set(prev) : new Set<string>()
      if (next.has(playerId)) next.delete(playerId)
      else next.add(playerId)
      return next
    })
  }, [])

  if (error && !tree) return <p className="p-6 text-sm text-err" data-testid="units-error">{error}</p>
  if (!tree) return <p className="p-6 text-sm text-muted">Loading the units…</p>

  const totals = countAll(tree)
  const command = tree.platoons.find((p) => p.isCommandElement) ?? null
  const fieldPlatoons = tree.platoons.filter((p) => !p.isCommandElement)
  const side = plan.facts.shortName
  const pickerOn = fieldPlatoons.length >= PICKER_FROM
  // A platoon that was deleted, or a picker that went away, falls back to all platoons.
  const focus = pickerOn && fieldPlatoons.some((p) => p.id === shownPlatoon) ? shownPlatoon : 'all'
  const visiblePlatoons = focus === 'all' ? fieldPlatoons : fieldPlatoons.filter((p) => p.id === focus)

  const dropMove = (dest: Dest) => (e: React.DragEvent) => {
    e.preventDefault()
    setDragging(false)
    const id = e.dataTransfer.getData('text/plain')
    if (id) void move(idsFor(id), dest)
  }

  return (
    <div className="p-6" data-testid="units-page">
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div className="max-w-2xl">
          <h1 className="text-2xl font-bold text-fg">Units</h1>
          <p className="mt-1 text-sm text-muted">
            Drag {side} players into squads, or select several and use Move to. Club-mates are kept
            together in the list.
          </p>
        </div>
        <AddUnit
          label="Add platoon"
          testid="add-platoon"
          placeholder="Platoon name"
          onCreate={async (name) => { await post(`/plans/${planId}/platoons`, { name }); await load() }}
          onError={setError}
        />
      </header>

      <div className="mt-3 flex flex-wrap items-center gap-x-6 gap-y-1 text-[13px] text-muted">
        <span>
          <span className="font-semibold text-fg">{plan.facts.sideName}</span> · {totals.players} players ·{' '}
          {totals.platoons} platoons · {totals.squads} squads
        </span>
        <span>Squad size {SQUAD_SIZE} · set in Faction settings</span>
      </div>

      {error && <p className="mt-3 text-sm text-err" data-testid="units-error">{error}</p>}

      <div className="mt-5 grid grid-cols-1 gap-5 lg:grid-cols-[320px_1fr]">
        <NotAssigned
          players={tree.unassignedPlayers}
          filter={filter}
          onFilter={setFilter}
          selected={selected}
          onToggle={toggleSelect}
          menuFor={menuFor}
          onMenu={setMenuFor}
          idsFor={idsFor}
          tree={tree}
          onMove={move}
          onDragState={setDragging}
          dropHere={dropMove({ kind: 'none' })}
          busy={busy}
        />

        <div className="min-w-0 space-y-4">
          {command && (
            <CommandCard
              platoon={command}
              onDrop={dropMove({ kind: 'platoon', id: command.id })}
              dragging={dragging}
            />
          )}

          {fieldPlatoons.length === 0 && (
            <p className="rounded-control border border-dashed border-line p-8 text-center text-sm text-muted" data-testid="no-platoons">
              No platoons yet. Use "Add platoon" to build {side}'s units.
            </p>
          )}

          {pickerOn && <PlatoonPicker platoons={fieldPlatoons} value={focus} onChange={setShownPlatoon} />}

          <div className="grid grid-cols-1 gap-4 xl:grid-cols-2">
            {visiblePlatoons.map((platoon) => (
              <PlatoonCard
                key={platoon.id}
                planId={planId}
                platoon={platoon}
                selected={selected}
                onToggle={toggleSelect}
                menuFor={menuFor}
                onMenu={setMenuFor}
                idsFor={idsFor}
                tree={tree}
                onMove={move}
                onDragState={setDragging}
                dragging={dragging}
                onReload={load}
                onError={setError}
              />
            ))}
          </div>
        </div>
      </div>
    </div>
  )
}

/* ── The "Not assigned" column ──────────────────────────────────────────────────────────────── */

function NotAssigned(props: {
  players: UnitPlayer[]
  filter: string
  onFilter: (v: string) => void
  selected: Set<string>
  onToggle: (id: string, additive: boolean) => void
  menuFor: string | null
  onMenu: (id: string | null) => void
  idsFor: (id: string) => string[]
  tree: UnitsHierarchy
  onMove: (ids: string[], dest: Dest) => void | Promise<void>
  onDragState: (on: boolean) => void
  dropHere: (e: React.DragEvent) => void
  busy: boolean
}) {
  const { players, filter } = props
  const q = filter.trim().toLowerCase()
  const shown = q
    ? players.filter((p) => `${p.callsign ?? ''} ${p.name} ${p.teamAffiliation ?? ''}`.toLowerCase().includes(q))
    : players

  // Club-mates kept together: group by team, "No club" last. The board shows a club heading per group.
  const groups = new Map<string, UnitPlayer[]>()
  for (const p of shown) {
    const key = p.teamAffiliation ?? ''
    const list = groups.get(key) ?? []
    list.push(p)
    groups.set(key, list)
  }
  const ordered = [...groups.entries()].sort(([a], [b]) => (a === '' ? 1 : b === '' ? -1 : a.localeCompare(b)))

  return (
    <aside
      className="h-fit rounded-card border border-line bg-raised/40 p-3"
      data-testid="not-assigned"
      onDragOver={(e) => { e.preventDefault() }}
      onDrop={props.dropHere}
    >
      <div className="flex items-center justify-between px-1">
        <h2 className="text-sm font-semibold text-fg">
          Not assigned <span className="ml-1 rounded-full bg-raised px-2 py-0.5 text-xs text-warn">{players.length}</span>
        </h2>
      </div>
      <input
        type="search"
        value={filter}
        onChange={(e) => { props.onFilter(e.target.value) }}
        placeholder="Filter"
        aria-label="Filter not-assigned players"
        data-testid="not-assigned-filter"
        className="mt-2 w-full rounded-chip border border-line bg-bg px-3 py-1.5 text-sm text-fg"
      />

      <div className="mt-3 space-y-4">
        {ordered.map(([team, list]) => (
          <div key={team || 'no-club'}>
            <div className="flex items-center justify-between px-1">
              <span className="text-[11px] font-semibold uppercase tracking-wide text-muted">
                {team || 'No club'} · {list.length}
              </span>
              <MoveAll team={team || 'no-club'} ids={list.map((p) => p.id)} tree={props.tree} onMove={props.onMove} />
            </div>
            <ul className="mt-1">
              {list.map((p) => (
                <PlayerRow
                  key={p.id}
                  player={p}
                  selected={props.selected.has(p.id)}
                  onToggle={props.onToggle}
                  menuOpen={props.menuFor === p.id}
                  onMenu={props.onMenu}
                  idsFor={props.idsFor}
                  tree={props.tree}
                  onMove={props.onMove}
                  onDragState={props.onDragState}
                  selectionSize={props.selected.has(p.id) ? props.selected.size : 1}
                />
              ))}
            </ul>
          </div>
        ))}
        {shown.length === 0 && (
          <p className="px-1 py-6 text-center text-xs text-muted" data-testid="not-assigned-empty">
            {players.length === 0 ? 'Everyone is in a unit.' : 'No one matches the filter.'}
          </p>
        )}
      </div>
    </aside>
  )
}

/** "Move all" for a club: a small select whose one job is to move the whole group to one unit. */
function MoveAll(props: { team: string; ids: string[]; tree: UnitsHierarchy; onMove: (ids: string[], dest: Dest) => void | Promise<void> }) {
  if (props.ids.length === 0) return null
  return (
    <select
      aria-label={`Move all of ${props.team} to a unit`}
      data-testid={`move-all-${props.team}`}
      value=""
      className="rounded-tag border border-line bg-bg px-1 py-0.5 text-[11px] text-link"
      onChange={(e) => {
        const dest = parseDest(e.target.value)
        if (dest) void props.onMove(props.ids, dest)
        e.currentTarget.value = ''
      }}
    >
      <option value="">Move all…</option>
      {destOptions(props.tree)}
    </select>
  )
}

/* ── A single draggable player row, with its "Move to" menu ──────────────────────────────────── */

function PlayerRow(props: {
  player: UnitPlayer
  selected: boolean
  onToggle: (id: string, additive: boolean) => void
  menuOpen: boolean
  onMenu: (id: string | null) => void
  idsFor: (id: string) => string[]
  tree: UnitsHierarchy
  onMove: (ids: string[], dest: Dest) => void | Promise<void>
  onDragState: (on: boolean) => void
  selectionSize: number
  /** Set the real unit role (#1247). Only passed for a player who is in a squad, because a leader needs a unit. */
  onUnitRole?: (id: string, unitRole: UnitRoleChoice) => void | Promise<void>
}) {
  const { player, selected } = props
  const isSquadLeader = player.unitRole === 'SquadLeader'
  const isPlatoonLeader = player.unitRole === 'PlatoonLeader'
  return (
    <li
      draggable
      data-testid={`player-${player.id}`}
      onDragStart={(e) => {
        e.dataTransfer.setData('text/plain', player.id)
        e.dataTransfer.effectAllowed = 'move'
        props.onDragState(true)
      }}
      onDragEnd={() => { props.onDragState(false) }}
      onClick={(e) => {
        if (e.metaKey || e.ctrlKey) props.onToggle(player.id, true)
        /* H02: on a phone a plain tap opens the move sheet. A phone cannot drag a row and cannot Ctrl-click. */
        else if (isPhone()) props.onMenu(player.id)
      }}
      className={cn(
        'group relative flex cursor-grab items-center gap-2 rounded-chip px-1.5 py-2 md:py-1',
        selected ? 'bg-link/15 ring-1 ring-link' : 'hover:bg-raised',
      )}
      aria-selected={selected}
    >
      <GripVertical size={13} className="shrink-0 text-muted/50" aria-hidden />
      <PlayerLabel player={player} />
      {isSquadLeader && <span className="ml-auto rounded-tag bg-ok/15 px-1 text-[10px] font-bold uppercase text-ok">SL</span>}
      {isPlatoonLeader && <span className="ml-auto rounded-tag bg-ok/15 px-1 text-[10px] font-bold uppercase text-ok">PL</span>}
      <button
        type="button"
        data-testid={`move-${player.id}`}
        aria-label={`Move ${player.callsign ?? player.name} to a unit`}
        onClick={(e) => { e.stopPropagation(); props.onMenu(props.menuOpen ? null : player.id) }}
        className={cn('flex items-center gap-0.5 rounded-tag px-1 text-[11px] text-link', isSquadLeader || isPlatoonLeader ? 'ml-1' : 'ml-auto')}
      >
        Move to <ChevronDown size={12} aria-hidden />
      </button>
      {props.menuOpen && (
        <MoveSheet
          tree={props.tree}
          player={player}
          count={props.selectionSize}
          onUnitRole={props.onUnitRole}
          onPick={(dest) => { void props.onMove(props.idsFor(player.id), dest) }}
          onClose={() => { props.onMenu(null) }}
        />
      )}
      {props.menuOpen && (
        <MoveMenu
          tree={props.tree}
          player={player}
          countHint={props.selectionSize}
          onUnitRole={props.onUnitRole}
          onPick={(dest) => { void props.onMove(props.idsFor(player.id), dest) }}
          onClose={() => { props.onMenu(null) }}
        />
      )}
    </li>
  )
}

/** The inline "Move to" menu: Not assigned, then each platoon HQ and its squads. */
function MoveMenu(props: {
  tree: UnitsHierarchy
  player: UnitPlayer
  countHint: number
  onUnitRole?: (id: string, unitRole: UnitRoleChoice) => void | Promise<void>
  onPick: (dest: Dest) => void
  onClose: () => void
}) {
  const { player } = props
  return (
    <div
      role="menu"
      data-testid="move-menu"
      className="absolute right-0 top-full z-20 mt-1 hidden max-h-72 w-56 overflow-y-auto rounded-control border border-line bg-bg p-1 shadow-lg md:block"
    >
      {/* m17 (review M1b, section 8.7): the unit-role select used to sit in each row. A squad card is
       * one third of a 1440 page, so the select left room for one to three letters of the name. Here
       * it takes no row space, and the role stays one click away, next to the other per-player change.
       * The phone sets the role in the move sheet, as before. Only for one player: a role is personal. */}
      {props.onUnitRole && props.countHint <= 1 && (
        <label className="block border-b border-line px-2 pb-2 pt-1 text-[11px] text-muted">
          Unit role
          <select
            data-testid={`unit-role-${player.id}`}
            aria-label={`Unit role of ${player.callsign ?? player.name}`}
            value={player.unitRole === 'SquadLeader' ? 'squadLeader' : player.unitRole === 'PlatoonLeader' ? 'platoonLeader' : 'player'}
            onClick={(e) => { e.stopPropagation() }}
            onChange={(e) => { void props.onUnitRole?.(player.id, e.target.value as UnitRoleChoice) }}
            className="mt-1 block w-full rounded-tag border border-line bg-bg px-1 py-0.5 text-[12px] text-fg"
          >
            <option value="player">Player</option>
            <option value="squadLeader">Squad leader</option>
            <option value="platoonLeader">Platoon leader</option>
          </select>
        </label>
      )}
      <div className="px-2 py-1 text-[11px] text-muted">
        {props.countHint > 1 ? `Move ${props.countHint} players to…` : 'Move to…'}
      </div>
      <MenuItem label="Not assigned" onClick={() => { props.onPick({ kind: 'none' }); props.onClose() }} />
      {props.tree.platoons.map((p) => (
        <div key={p.id} className="mt-1">
          <MenuItem label={`${p.name} · HQ`} onClick={() => { props.onPick({ kind: 'platoon', id: p.id }); props.onClose() }} />
          {p.squads.map((s) => (
            <MenuItem
              key={s.id}
              indent
              disabled={playersOfSquad(s) >= SQUAD_SIZE}
              label={`${s.name}${playersOfSquad(s) >= SQUAD_SIZE ? ' · full' : ''}`}
              onClick={() => { props.onPick({ kind: 'squad', id: s.id }); props.onClose() }}
            />
          ))}
        </div>
      ))}
    </div>
  )
}

/** True on a phone-width screen. matchMedia is missing in a test DOM, where nothing counts as a phone. */
function isPhone(): boolean {
  return typeof window !== 'undefined' && typeof window.matchMedia === 'function' && window.matchMedia('(max-width: 767px)').matches
}

/** Where a player is now, for the sheet's sub-line ("not assigned", a squad name, or a platoon HQ). */
function locate(tree: UnitsHierarchy, playerId: string): { platoonId: string | null; where: string } {
  for (const p of tree.platoons) {
    if (p.hqPlayers.some((x) => x.id === playerId)) return { platoonId: p.id, where: `${p.name} HQ` }
    for (const s of p.squads) if (s.players.some((x) => x.id === playerId)) return { platoonId: p.id, where: s.name }
  }
  return { platoonId: null, where: 'not assigned' }
}

const sameDest = (a: Dest | null, b: Dest) => a !== null && a.kind === b.kind && (a.kind === 'none' || (b.kind !== 'none' && a.id === b.id))

/** One radio row in the move sheet. A 44-px-high row, so a thumb hits it (WCAG 2.2 target size). */
function SheetRow(props: { selected: boolean; onSelect: () => void; title: string; detail?: string; disabled?: boolean; full?: boolean }) {
  return (
    <label
      className={cn(
        'flex min-h-11 cursor-pointer items-center gap-3 rounded-control border px-3 py-2',
        props.selected ? 'border-link bg-link/10' : 'border-transparent',
        props.disabled && 'cursor-not-allowed opacity-60',
      )}
    >
      <input type="radio" name="move-target" disabled={props.disabled} checked={props.selected} onChange={props.onSelect} className="size-4 accent-link" />
      <span className="min-w-0">
        <span className="block text-[15px] font-semibold text-fg">{props.title}</span>
        {props.detail && <span className={cn('block text-[12.5px]', props.full ? 'text-warn' : 'text-muted')}>{props.detail}</span>}
      </span>
    </label>
  )
}

/*
 * H02, the phone's move sheet (#1021). A phone cannot drag a row, so a tap opens this sheet: pick a
 * squad of ONE platoon, switch platoon with the select, then press Move to. The two-step pick (choose,
 * then confirm) stops a thumb-slip from moving someone, and it shows each squad's count, how many
 * club-mates it holds, and the word "full", so the leader decides with the facts in front of them.
 * Every squad on the side is reachable: the select lists every platoon.
 */
function MoveSheet(props: {
  tree: UnitsHierarchy
  player: UnitPlayer
  count: number
  onUnitRole?: (id: string, unitRole: UnitRoleChoice) => void | Promise<void>
  onPick: (dest: Dest) => void
  onClose: () => void
}) {
  const { tree, player } = props
  const here = locate(tree, player.id)
  const firstWithSquads = tree.platoons.find((p) => p.squads.length > 0) ?? tree.platoons[0]
  const [platoonId, setPlatoonId] = useState<string>(here.platoonId ?? firstWithSquads?.id ?? '')
  const [choice, setChoice] = useState<Dest | null>(null)
  const platoon = tree.platoons.find((p) => p.id === platoonId)
  const team = player.teamAffiliation

  const label =
    choice === null ? null
    : choice.kind === 'none' ? 'Not assigned'
    : choice.kind === 'platoon' ? `${platoon?.name ?? 'the platoon'} HQ`
    : platoon?.squads.find((s) => s.id === choice.id)?.name ?? 'the squad'

  const pick = (dest: Dest) => ({ selected: sameDest(choice, dest), onSelect: () => { setChoice(dest) } })

  return (
    <>
      <div className="fixed inset-0 z-30 bg-black/60 md:hidden" onClick={props.onClose} aria-hidden />
      <div
        role="dialog"
        aria-modal="true"
        aria-label={props.count > 1 ? `Move ${props.count} players` : `Move ${player.callsign ?? player.name}`}
        data-testid="move-sheet"
        className="fixed inset-x-0 bottom-0 z-40 max-h-[85vh] cursor-default overflow-y-auto rounded-t-dialog border-t border-line bg-raised p-5 md:hidden"
        onClick={(e) => { e.stopPropagation() }}
        onDragStart={(e) => { e.preventDefault(); e.stopPropagation() }}
      >
        <h2 className="text-[18px] font-bold text-fg">
          {props.count > 1 ? `Move ${props.count} players` : `Move ${player.callsign ?? player.name}`}
        </h2>
        {props.count === 1 && (
          <p className="mt-0.5 text-[13px] text-muted">
            {player.name} · {here.where} · {team ?? 'no team'}
          </p>
        )}

        {props.onUnitRole && props.count === 1 && (
          <label className="mt-4 block text-[13px] text-muted">
            Unit role
            <select
              data-testid="sheet-unit-role"
              value={player.unitRole === 'SquadLeader' ? 'squadLeader' : player.unitRole === 'PlatoonLeader' ? 'platoonLeader' : 'player'}
              onChange={(e) => { void props.onUnitRole?.(player.id, e.target.value as UnitRoleChoice) }}
              className="mt-1 w-full rounded-control border border-line bg-bg px-3 py-3 text-[14px] text-fg"
            >
              <option value="player">Player</option>
              <option value="squadLeader">Squad leader</option>
              <option value="platoonLeader">Platoon leader</option>
            </select>
          </label>
        )}

        <select
          aria-label="Platoon"
          data-testid="sheet-platoon"
          value={platoonId}
          onChange={(e) => { setPlatoonId(e.target.value); setChoice(null) }}
          className="mt-3 w-full rounded-control border border-line bg-bg px-3 py-3 text-[14px] text-fg"
        >
          {tree.platoons.map((p) => (
            <option key={p.id} value={p.id}>
              {p.name} · {p.squads.length} {p.squads.length === 1 ? 'squad' : 'squads'}
            </option>
          ))}
        </select>

        <div className="mt-3 space-y-1" role="radiogroup" aria-label="Where to">
          {platoon && <SheetRow {...pick({ kind: 'platoon', id: platoon.id })} title={`${platoon.name} HQ`} />}
          {platoon?.squads.map((s) => {
            const n = s.players.length
            const isFull = n >= SQUAD_SIZE
            const mates = team ? s.players.filter((x) => x.teamAffiliation === team).length : 0
            const detail = `${n}/${SQUAD_SIZE}${isFull ? ' · full' : ''}${mates > 0 ? ` · ${mates} from ${team}` : ''}`
            return <SheetRow key={s.id} {...pick({ kind: 'squad', id: s.id })} title={s.name} detail={detail} disabled={isFull} full={isFull} />
          })}
          <SheetRow {...pick({ kind: 'none' })} title="Not assigned" />
        </div>

        <button
          type="button"
          disabled={choice === null}
          data-testid="sheet-confirm"
          onClick={() => { if (choice) { props.onPick(choice); props.onClose() } }}
          className="mt-4 w-full rounded-control bg-button px-4 py-3 text-[15px] font-semibold text-ink disabled:opacity-50"
        >
          {label ? `Move to ${label}` : 'Choose where to move'}
        </button>
        <button
          type="button"
          onClick={props.onClose}
          className="mt-2 w-full rounded-control border border-line px-4 py-3 text-[15px] font-semibold text-fg"
        >
          Cancel
        </button>
      </div>
    </>
  )
}

function MenuItem(props: { label: string; onClick: () => void; indent?: boolean; disabled?: boolean }) {
  return (
    <button
      type="button"
      role="menuitem"
      disabled={props.disabled}
      onClick={props.onClick}
      className={cn(
        'block w-full truncate rounded-tag px-2 py-1 text-left text-[13px] hover:bg-raised disabled:opacity-40 disabled:hover:bg-transparent',
        props.indent ? 'pl-5 text-muted' : 'font-medium text-fg',
      )}
    >
      {props.label}
    </button>
  )
}

/**
 * Which platoons the builder shows (#1081). Buttons on a desktop, wrapped onto more lines when there
 * are many, so the row never scrolls sideways. A phone gets a select, like the move sheet: ten
 * buttons would take half of a 390-wide screen. Each platoon shows its count, so the leader sees
 * where the places are before opening it.
 */
function PlatoonPicker(props: { platoons: UnitPlatoon[]; value: string; onChange: (id: string) => void }) {
  const { platoons, value } = props
  const chip = (id: string, label: string, detail: string) => (
    <button
      key={id}
      type="button"
      aria-pressed={value === id}
      data-testid={`platoon-pick-${id}`}
      onClick={() => props.onChange(id)}
      className={cn(
        'rounded-chip border px-3 py-1.5 text-[13px]',
        value === id ? 'border-link bg-link/15 font-semibold text-fg' : 'border-line text-muted hover:text-fg',
      )}
    >
      {label} <span className="tabular-nums text-muted">{detail}</span>
    </button>
  )
  return (
    <div data-testid="platoon-picker">
      <div className="hidden flex-wrap gap-2 md:flex" role="group" aria-label="Show platoon">
        {chip('all', 'All platoons', String(platoons.length))}
        {platoons.map((p) => {
          const { filled, cap } = platoonFill(p)
          return chip(p.id, p.name, `${filled}/${cap}`)
        })}
      </div>
      <select
        aria-label="Show platoon"
        data-testid="platoon-pick-select"
        value={value}
        onChange={(e) => props.onChange(e.target.value)}
        className="w-full rounded-control border border-line bg-bg px-3 py-3 text-[14px] text-fg md:hidden"
      >
        <option value="all">All platoons ({platoons.length})</option>
        {platoons.map((p) => {
          const { filled, cap } = platoonFill(p)
          return <option key={p.id} value={p.id}>{p.name} · {filled}/{cap}</option>
        })}
      </select>
    </div>
  )
}

/* ── Platoon and squad cards ─────────────────────────────────────────────────────────────────── */

function CommandCard(props: { platoon: UnitPlatoon; onDrop: (e: React.DragEvent) => void; dragging: boolean }) {
  const { platoon } = props
  const names = platoon.hqPlayers.map((p) => p.callsign ?? p.name).join(', ')
  return (
    <div
      className={cn('rounded-card border border-line p-4', props.dragging && 'border-link/60')}
      data-testid={`platoon-${platoon.id}`}
      onDragOver={(e) => { e.preventDefault() }}
      onDrop={props.onDrop}
    >
      <div className="text-[15px] font-bold text-fg">{platoon.name}</div>
      <div className="mt-0.5 text-[13px] text-muted">
        {names ? `HQ: ${names}` : 'Drop players here for the command element.'}
      </div>
    </div>
  )
}

function PlatoonCard(props: {
  planId: string
  platoon: UnitPlatoon
  selected: Set<string>
  onToggle: (id: string, additive: boolean) => void
  menuFor: string | null
  onMenu: (id: string | null) => void
  idsFor: (id: string) => string[]
  tree: UnitsHierarchy
  onMove: (ids: string[], dest: Dest) => void | Promise<void>
  onDragState: (on: boolean) => void
  dragging: boolean
  onReload: () => Promise<void>
  onError: (m: string | null) => void
}) {
  const { planId, platoon } = props
  const { filled, cap } = platoonFill(platoon)
  const leader = [...platoon.hqPlayers, ...platoon.squads.flatMap((s) => s.players)]
    .find((p) => p.unitRole === 'PlatoonLeader')

  return (
    <section className="rounded-card border border-line p-3" data-testid={`platoon-${platoon.id}`}>
      <header className="flex items-start justify-between gap-2 px-1">
        <div className="min-w-0">
          <UnitName
            name={platoon.name}
            testid={`platoon-name-${platoon.id}`}
            onRename={async (name) => { await put(`/plans/${planId}/platoons/${platoon.id}`, { name }); await props.onReload() }}
            onDelete={async () => { await del(`/plans/${planId}/platoons/${platoon.id}`); await props.onReload() }}
            deleteHint="Its squads go too. Players return to Not assigned."
            onError={props.onError}
            titleClass="text-[15px] font-bold text-fg"
          />
          <div className="text-[12.5px] text-muted">
            {leader ? `Leader ${leader.callsign ?? leader.name}` : 'Leader no one yet'} · {filled}/{cap}
          </div>
        </div>
      </header>

      <div className="mt-2 space-y-2">
        {platoon.squads.map((squad) => (
          <SquadCard
            key={squad.id}
            planId={planId}
            squad={squad}
            selected={props.selected}
            onToggle={props.onToggle}
            menuFor={props.menuFor}
            onMenu={props.onMenu}
            idsFor={props.idsFor}
            tree={props.tree}
            onMove={props.onMove}
            onDragState={props.onDragState}
            dragging={props.dragging}
            onReload={props.onReload}
            onError={props.onError}
          />
        ))}
      </div>

      <div className="mt-2 px-1">
        <AddUnit
          label="Add squad"
          testid={`add-squad-${platoon.id}`}
          placeholder="Squad name"
          small
          onCreate={async (name) => { await post(`/plans/${planId}/platoons/${platoon.id}/squads`, { name }); await props.onReload() }}
          onError={props.onError}
        />
      </div>
    </section>
  )
}

function SquadCard(props: {
  planId: string
  squad: UnitSquad
  selected: Set<string>
  onToggle: (id: string, additive: boolean) => void
  menuFor: string | null
  onMenu: (id: string | null) => void
  idsFor: (id: string) => string[]
  tree: UnitsHierarchy
  onMove: (ids: string[], dest: Dest) => void | Promise<void>
  onDragState: (on: boolean) => void
  dragging: boolean
  onReload: () => Promise<void>
  onError: (m: string | null) => void
}) {
  const { planId, squad } = props
  const count = squad.players.length
  const isFull = count >= SQUAD_SIZE
  /* A full squad takes no more players, so its rows are noise while the leader fills the others
   * (#1081, Review 2 Minor 24). It starts collapsed to its header; one button shows the rows again. */
  const [open, setOpen] = useState(false)
  const collapsed = isFull && !open

  const onDrop = (e: React.DragEvent) => {
    if (isFull) return // a full squad refuses the drop (board H01); onDragOver below never allowed it
    e.preventDefault()
    props.onDragState(false)
    const id = e.dataTransfer.getData('text/plain')
    if (id) void props.onMove(props.idsFor(id), { kind: 'squad', id: squad.id })
  }

  return (
    <div
      className={cn(
        'rounded-control border bg-raised/40 p-2',
        isFull ? 'border-line' : 'border-line',
        props.dragging && !isFull && 'border-dashed border-link/70',
      )}
      data-testid={`squad-${squad.id}`}
      onDragOver={(e) => { if (!isFull) e.preventDefault() }}
      onDrop={onDrop}
    >
      <header className="flex items-center justify-between px-1">
        <UnitName
          name={squad.name}
          testid={`squad-name-${squad.id}`}
          onRename={async (name) => { await put(`/plans/${planId}/squads/${squad.id}`, { name }); await props.onReload() }}
          onDelete={async () => { await del(`/plans/${planId}/squads/${squad.id}`); await props.onReload() }}
          deleteHint="Its players return to Not assigned."
          onError={props.onError}
          titleClass="text-[13px] font-semibold text-fg"
        />
        <span className="flex items-center gap-1.5 text-[12px]">
          {isFull && <span className="font-bold uppercase text-warn" data-testid={`squad-full-${squad.id}`}>full</span>}
          <span className={cn('tabular-nums', isFull ? 'font-semibold text-warn' : 'text-muted')} data-testid={`squad-count-${squad.id}`}>
            {count}/{SQUAD_SIZE}
          </span>
        </span>
      </header>

      {isFull && (
        <button
          type="button"
          aria-expanded={open}
          data-testid={`squad-toggle-${squad.id}`}
          onClick={() => setOpen((o) => !o)}
          className="mt-1 flex items-center gap-1 px-1 text-[12px] text-link"
        >
          <ChevronDown className={cn('h-3.5 w-3.5 transition-transform', !open && '-rotate-90')} aria-hidden />
          {open ? 'Hide players' : `Show ${count} players`}
        </button>
      )}

      {collapsed ? null : count === 0 ? (
        <p className="px-1 py-2 text-[12px] text-muted" data-testid={`squad-empty-${squad.id}`}>
          Empty. Drag players here or pick a squad leader.
        </p>
      ) : (
        <ul className="mt-1">
          {squad.players.map((p) => (
            <PlayerRow
              key={p.id}
              player={p}
              selected={props.selected.has(p.id)}
              onToggle={props.onToggle}
              menuOpen={props.menuFor === p.id}
              onMenu={props.onMenu}
              idsFor={props.idsFor}
              tree={props.tree}
              onMove={props.onMove}
              onDragState={props.onDragState}
              selectionSize={props.selected.has(p.id) ? props.selected.size : 1}
              onUnitRole={async (id, unitRole) => {
                try {
                  props.onError(null)
                  await patch(`/plans/${planId}/players/${id}/unit-role`, { unitRole })
                } catch (e) {
                  props.onError(e instanceof ApiError ? e.message : 'Could not set the unit role.')
                }
                await props.onReload()
              }}
            />
          ))}
        </ul>
      )}
    </div>
  )
}

/* ── Small inline editors: a unit name (rename/delete) and an "add unit" control ─────────────── */

function UnitName(props: {
  name: string
  testid: string
  titleClass: string
  deleteHint: string
  onRename: (name: string) => Promise<void>
  onDelete: () => Promise<void>
  onError: (m: string | null) => void
}) {
  const [mode, setMode] = useState<'view' | 'rename' | 'confirm'>('view')
  const [value, setValue] = useState(props.name)
  const [working, setWorking] = useState(false)

  const guard = async (fn: () => Promise<void>) => {
    setWorking(true)
    props.onError(null)
    try { await fn(); setMode('view') }
    catch (e: unknown) { props.onError(nameError(e)) }
    finally { setWorking(false) }
  }

  if (mode === 'rename') {
    return (
      <form
        className="flex items-center gap-1"
        onSubmit={(e) => { e.preventDefault(); const n = value.trim(); if (n) void guard(() => props.onRename(n)) }}
      >
        <input
          autoFocus
          maxLength={32}
          value={value}
          onChange={(e) => { setValue(e.target.value) }}
          aria-label="Unit name"
          data-testid={`${props.testid}-input`}
          className="w-40 rounded-tag border border-line bg-bg px-2 py-0.5 text-sm text-fg"
        />
        <button type="submit" disabled={working} data-testid={`${props.testid}-save`} className="text-[12px] text-link disabled:opacity-50">Save</button>
        <button type="button" onClick={() => { setValue(props.name); setMode('view') }} className="text-[12px] text-muted">Cancel</button>
      </form>
    )
  }

  if (mode === 'confirm') {
    return (
      <span className="flex items-center gap-2">
        <span className="text-[12px] text-warn">Delete? {props.deleteHint}</span>
        <button type="button" disabled={working} onClick={() => void guard(props.onDelete)} data-testid={`${props.testid}-delete-confirm`} className="text-[12px] font-semibold text-err disabled:opacity-50">Delete</button>
        <button type="button" onClick={() => { setMode('view') }} className="text-[12px] text-muted">Keep</button>
      </span>
    )
  }

  return (
    <span className="group/name flex items-center gap-1.5">
      <span className={props.titleClass} data-testid={props.testid}>{props.name}</span>
      <button type="button" onClick={() => { setValue(props.name); setMode('rename') }} data-testid={`${props.testid}-rename`} className="text-[11px] text-muted hover:text-link focus-visible:opacity-100 md:opacity-0 md:group-hover/name:opacity-100">Rename</button>
      <button type="button" onClick={() => { setMode('confirm') }} data-testid={`${props.testid}-delete`} className="text-[11px] text-muted hover:text-err focus-visible:opacity-100 md:opacity-0 md:group-hover/name:opacity-100">Delete</button>
    </span>
  )
}

function AddUnit(props: {
  label: string
  testid: string
  placeholder: string
  small?: boolean
  onCreate: (name: string) => Promise<void>
  onError: (m: string | null) => void
}) {
  const [open, setOpen] = useState(false)
  const [value, setValue] = useState('')
  const [working, setWorking] = useState(false)

  if (!open) {
    return (
      <button
        type="button"
        data-testid={props.testid}
        onClick={() => { setOpen(true) }}
        className={cn(
          'inline-flex items-center gap-1 rounded-chip font-medium',
          props.small ? 'px-1 py-0.5 text-[12px] text-link' : 'bg-button px-3 py-2 text-sm text-ink',
        )}
      >
        <Plus size={props.small ? 13 : 16} aria-hidden /> {props.label}
      </button>
    )
  }

  return (
    <form
      className="flex items-center gap-1"
      onSubmit={(e) => {
        e.preventDefault()
        const name = value.trim()
        if (!name) return
        setWorking(true)
        props.onError(null)
        props.onCreate(name)
          .then(() => { setValue(''); setOpen(false) })
          .catch((err: unknown) => { props.onError(nameError(err)) })
          .finally(() => { setWorking(false) })
      }}
    >
      <input
        autoFocus
        maxLength={32}
        value={value}
        onChange={(e) => { setValue(e.target.value) }}
        placeholder={props.placeholder}
        aria-label={props.placeholder}
        data-testid={`${props.testid}-input`}
        className="w-44 rounded-tag border border-line bg-bg px-2 py-1 text-sm text-fg"
      />
      <button type="submit" disabled={working} className="rounded-tag bg-button px-2 py-1 text-[12px] font-medium text-ink disabled:opacity-50">Add</button>
      <button type="button" onClick={() => { setValue(''); setOpen(false); props.onError(null) }} className="text-[12px] text-muted">Cancel</button>
    </form>
  )
}

/* ── shared bits ─────────────────────────────────────────────────────────────────────────────── */

/** A name over the 32-character Tracking cap comes back as 400 nameTooLong; name it plainly. */
function nameError(e: unknown): string {
  if (e instanceof ApiError && e.reason === 'nameTooLong') return 'That name is too long. Keep it to 32 characters, the Tracking limit.'
  return e instanceof Error ? e.message : 'That did not work.'
}

function parseDest(value: string): Dest | null {
  if (value === 'none') return { kind: 'none' }
  if (value.startsWith('squad:')) return { kind: 'squad', id: value.slice(6) }
  if (value.startsWith('platoon:')) return { kind: 'platoon', id: value.slice(8) }
  return null
}

function destOptions(tree: UnitsHierarchy) {
  return (
    <>
      <option value="none">Not assigned</option>
      {tree.platoons.map((p) => (
        <optgroup key={p.id} label={p.name}>
          <option value={`platoon:${p.id}`}>{p.name} · HQ</option>
          {p.squads.map((s) => (
            <option key={s.id} value={`squad:${s.id}`} disabled={s.players.length >= SQUAD_SIZE}>
              {s.name}{s.players.length >= SQUAD_SIZE ? ' · full' : ''}
            </option>
          ))}
        </optgroup>
      ))}
    </>
  )
}
