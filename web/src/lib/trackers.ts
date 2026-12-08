import type { SquadCoverageRow } from '@/lib/api'

/** The name to show in the "mail the app links" offer: the member of any squad with this id (#1272).
 * Kept out of components/MarkTracker.tsx, which may export only components (react-refresh). */
export function memberName(squads: SquadCoverageRow[], id: string): string {
  return squads.flatMap((q) => q.members).find((m) => m.playerId === id)?.name ?? 'this player'
}
