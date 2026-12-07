import { describe, expect, it } from 'vitest'

/**
 * M9 (#1253): Planning keeps its own copy of the map editor, on MapLibre 5, on purpose.
 *
 * The published package peers on maplibre-gl 4.x, which has a critical XSS advisory. Planning
 * cannot install it as published. Until the package moves to 5.x, the vendored copy stays and
 * this test guards the two things that would quietly undo the reason for the fork:
 *
 *   - maplibre-gl drifting back to a 4.x version in package.json;
 *   - the editor using the 4.x `preserveDrawingBuffer` option, which 5.x ignores. PNG export
 *     would then return a blank map, and nothing else would fail.
 *
 * Read through Vite's raw glob, not node:fs, because `pnpm build` type-checks this file and
 * tsconfig.app.json has no Node types (same reason as csp-guard.test.ts).
 */
const raw = import.meta.glob(['/package.json', '/src/vendor/map-editor/Editor.tsx'], {
  query: '?raw',
  import: 'default',
  eager: true,
}) as Record<string, string>

const pkg = JSON.parse(raw['/package.json']) as { dependencies: Record<string, string> }
const editor = raw['/src/vendor/map-editor/Editor.tsx']

describe('map editor fork (M9, #1253)', () => {
  it('pins maplibre-gl to an exact 5.x version', () => {
    const v = pkg.dependencies['maplibre-gl']
    expect(v, 'maplibre-gl must be an exact version, no range').toMatch(/^\d+\.\d+\.\d+$/)
    expect(Number(v.split('.')[0])).toBeGreaterThanOrEqual(5)
  })

  it('passes preserveDrawingBuffer inside canvasContextAttributes, the 5.x way', () => {
    expect(editor).toMatch(/canvasContextAttributes:\s*\{\s*preserveDrawingBuffer:\s*true\s*\}/)
    // A top-level option (4.x style) is ignored by 5.x. Strip the 5.x form and look again.
    const withoutNested = editor.replace(/canvasContextAttributes:\s*\{[^}]*\}/g, '')
    expect(withoutNested).not.toMatch(/[,{]\s*preserveDrawingBuffer\s*:/)
  })
})
