import { describe, expect, it } from 'vitest'

/* #1375. A side scroller must be a positioned element.
 *
 * `sr-only` text is `position: absolute`. Its containing block is the nearest positioned ancestor. When the
 * `overflow-x-auto` box is not positioned, the text is laid out against the page instead, so it escapes the
 * scroller and widens the whole document. Radio was 535 px wide on a 390 px phone and Faction settings was
 * 561 px: the "Edit" and "Actions" header text sat at the right edge of each table. The plan's section nav
 * had the same fault before (PlanWorkspace.tsx).
 *
 * happy-dom has no layout, so this reads the class names. The pixel check is in e2e/smoke.spec.ts
 * ("pages fit a phone"), which runs against the real stack in CI.
 */
const RAW = import.meta.glob(['/src/**/*.tsx', '!/src/**/__tests__/**', '!/src/vendor/**'], {
  query: '?raw', import: 'default', eager: true,
}) as Record<string, string>

const POSITIONED = /\b(relative|absolute|fixed|sticky)\b/

describe('side scrollers are positioned, #1375', () => {
  const scrollers = Object.entries(RAW).flatMap(([file, src]) =>
    [...src.matchAll(/className=(?:"([^"]*)"|\{`([^`]*)`\}|\{cn\(([^)]*)\)\})/g)]
      .map((m) => ({ file, cls: m[1] ?? m[2] ?? m[3] ?? '' }))
      .filter((x) => /\boverflow-x-(auto|scroll)\b/.test(x.cls)))

  it('finds the scrollers (else this test checks nothing)', () => {
    // Radio, Faction settings (2), Game day (2), Places to claim, Roster import (3), Your people (3),
    // Roster and the plan's section nav: 14 on 2026-12-09.
    expect(scrollers.length).toBeGreaterThanOrEqual(14)
    expect(scrollers.map((s) => s.file)).toEqual(expect.arrayContaining([
      '/src/pages/RadioPage.tsx', '/src/pages/FactionSettingsPage.tsx',
    ]))
  })

  it('every overflow-x scroller is positioned, so absolute children stay inside it', () => {
    const loose = scrollers.filter((s) => !POSITIONED.test(s.cls)).map((s) => `${s.file}: ${s.cls}`)
    expect(loose).toEqual([])
  })

  it('a scroller without a position fails this test', () => {
    // The check itself, against a planted case: a rule that passes everything must not pass this.
    expect(POSITIONED.test('mt-4 overflow-x-auto')).toBe(false)
    expect(POSITIONED.test('mt-4 relative overflow-x-auto')).toBe(true)
  })
})
