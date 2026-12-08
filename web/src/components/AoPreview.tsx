import { preview } from '@/lib/mapPack'

/**
 * The AO over Satellite tiles, drawn as one SVG so it scales. Tiles come from tiles.hexception.com,
 * the one map host the page allows. Shared by the side's map (MP1) and the field page (K00).
 */
export function AoPreview({ ring, width = 560, height = 342, testId = 'ao-preview' }: { ring: [number, number][] | null; width?: number; height?: number; testId?: string }) {
  const p = ring ? preview(ring, width, height) : null
  return (
    <div className="self-start overflow-hidden rounded-[10px] border border-line bg-raised" data-testid={testId}>
      <svg viewBox={`0 0 ${width} ${height}`} className="block h-auto w-full" role="img" aria-label="The AO over satellite imagery">
        {p?.tiles.map((t) => <image key={t.key} href={t.href} x={t.x} y={t.y} width={256} height={256} />)}
        {p && <polygon points={p.ring} fill="rgba(250, 204, 21, 0.08)" stroke="#FACC15" strokeWidth={3} strokeLinejoin="round" />}
      </svg>
    </div>
  )
}
