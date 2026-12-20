import { describe, expect, it } from 'vitest'

/* #1084, review 2 Minor 25.
 *
 * Two things a screenshot cannot hold in place and a later edit can quietly undo:
 *   1. Small controls (the copy icon on C04/E04, the "⋯" menus on G05) keep a 44 px touch target on
 *      a phone and at least 24 px (WCAG 2.2 2.5.8) with a mouse.
 *   2. The offline banner sits above every dialog scrim. Its 4.5:1 contrast is checked by axe in
 *      e2e/smoke.spec.ts; vitest does not load index.css, so the colour tokens are empty here.
 *
 * happy-dom has no layout, so the size check reads the class names. The real pixel check is the axe
 * and bounding-box test in e2e/smoke.spec.ts, which runs in CI against the real stack.
 *
 * Source is read through Vite's raw glob, not node:fs: tsconfig.app.json has no Node types, so
 * `pnpm build` would fail to type-check a test that imported it (the docker build did, first try).
 */
const RAW = import.meta.glob(['/src/**/*.tsx', '!/src/**/__tests__/**', '!/src/vendor/**'], {
  query: '?raw', import: 'default', eager: true,
}) as Record<string, string>
const raw = (rel: string): string => {
  const hit = RAW[`/src/${rel}`]
  if (hit === undefined) throw new Error(`${rel} not found by the glob`)
  return hit
}

describe('touch targets, #1084', () => {
  const read = raw

  it.each([
    ['pages/RecruitingPage.tsx', 'aria-label="Copy the join link"'],
    ['pages/GameDayPage.tsx', 'aria-label={`Actions for ${r.callsign}`}'],
    ['pages/FactionSettingsPage.tsx', 'aria-label={`Actions for ${m.displayName ?? m.email}`}'],
  ])('%s: the small control is 44 px on a phone', (rel, marker) => {
    const s = read(rel)
    const at = s.indexOf(marker)
    expect(at, `${marker} is still in ${rel}`).toBeGreaterThan(-1)
    // The className sits within the same opening tag as the label.
    const tag = s.slice(Math.max(0, at - 700), at + 400)
    expect(tag).toMatch(/\bh-11\b/)
  })

  it('the share chips and the per-link Copy keep a 44 px phone height', () => {
    expect(read('components/ShareRow.tsx').match(/min-h-11/g)?.length).toBe(3)
    expect(read('components/ClaimLinks.tsx')).toContain('min-h-11')
  })
})

describe('offline banner, #1084', () => {
  it('sits above every dialog scrim', () => {
    const banner = /z-\[(\d+)\]/.exec(raw('components/OfflineBanner.tsx'))
    expect(banner, 'the banner has an explicit z-index').not.toBeNull()
    const bannerZ = Number(banner![1])
    const scrims = Object.entries(RAW).flatMap(([f, src]) =>
      [...src.matchAll(/fixed inset-[^"']*?\bz-(?:\[(\d+)\]|(\d+))[^"']*?bg-black/g)]
        .map((m) => ({ f, z: Number(m[1] ?? m[2]) })))
    expect(scrims.length, 'found the scrims (else this test checks nothing)').toBeGreaterThanOrEqual(4)
    for (const s of scrims) expect(bannerZ, `${s.f} scrim z-${s.z}`).toBeGreaterThan(s.z)
  })
})
