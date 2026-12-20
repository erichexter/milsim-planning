/*
 * The shape a leader is drawing on the map editor (MP2), kept on this device (#1083, M2 review M2).
 *
 * WHY. The vendored editor holds a half-drawn boundary, route, zone or street only in React state. So
 * "Done", the side menu, a reload, or a save that fails (the editor clears a shape before it saves it)
 * used to throw the vertices away. #1083 says "nothing lost", and review 2 Minor 17 asked for drafts in
 * local storage. The editor writes the open draw here as it changes and reads it back when it mounts.
 *
 * The key is the plan's map: a plan has exactly one map (routes.tsx: /plans/:planId/map/edit), so plan
 * id plus "map" names it. It uses the X01 draft prefix, so a draft is "kept on this device" in the same
 * place as every other unsaved text.
 */
export type DrawKind = 'boundary' | 'route' | 'zone' | 'street'

export interface MapDraft {
  kind: DrawKind
  verts: [number, number][]
  /* The settings the leader picked for the shape, so a restored route or zone is the same one. */
  label?: string
  color?: string
  zoneType?: string
  opacity?: number
}

const KINDS: DrawKind[] = ['boundary', 'route', 'zone', 'street']

export const mapDraftKey = (planId: string) => `blufor_draft:map:${planId}`

function store(): Storage | null {
  try {
    return window.localStorage
  } catch {
    return null
  }
}

const isVert = (v: unknown): v is [number, number] =>
  Array.isArray(v) && v.length === 2 && v.every((n) => typeof n === 'number' && Number.isFinite(n))

/* Reads defensively: the value is on the device and may be from an older build or edited by hand. A bad
 * value gives no draft, never a crash in the editor. */
export function readMapDraft(planId: string | undefined): MapDraft | null {
  if (!planId) return null
  const raw = store()?.getItem(mapDraftKey(planId))
  if (!raw) return null
  try {
    const d = JSON.parse(raw) as Partial<MapDraft>
    if (!d || !KINDS.includes(d.kind as DrawKind) || !Array.isArray(d.verts) || !d.verts.every(isVert) || d.verts.length === 0) return null
    return {
      kind: d.kind as DrawKind,
      verts: d.verts,
      label: typeof d.label === 'string' ? d.label : undefined,
      color: typeof d.color === 'string' ? d.color : undefined,
      zoneType: typeof d.zoneType === 'string' ? d.zoneType : undefined,
      opacity: typeof d.opacity === 'number' ? d.opacity : undefined,
    }
  } catch {
    return null
  }
}

export function writeMapDraft(planId: string | undefined, draft: MapDraft) {
  if (!planId) return
  try {
    store()?.setItem(mapDraftKey(planId), JSON.stringify(draft))
  } catch {
    /* Storage full or blocked: the shape still lives in the editor, as it did before. */
  }
}

export function clearMapDraft(planId: string | undefined) {
  if (!planId) return
  store()?.removeItem(mapDraftKey(planId))
}
