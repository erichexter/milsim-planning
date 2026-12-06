import { execFileSync } from 'node:child_process'
import { join } from 'node:path'
import { describe, expect, it } from 'vitest'

/**
 * The copy check itself (#1014).
 *
 * Hex's rule: the opposing side is OPFOR, nothing requires a promoter, and our own words for
 * screens do not reach a reader. `tools/copy-check.mjs` enforces it; this proves the check works,
 * because a check nobody tests is a check that passes for the wrong reason.
 */

const REPO = join(import.meta.dirname, '..', '..', '..', '..')
const CHECK = join(REPO, 'tools', 'copy-check.mjs')

function run(dir: string): { code: number; out: string } {
  try {
    const out = execFileSync('node', [CHECK, dir], { cwd: REPO, encoding: 'utf8' })
    return { code: 0, out }
  } catch (e) {
    const err = e as { status?: number; stdout?: string; stderr?: string }
    return { code: err.status ?? 1, out: `${err.stdout ?? ''}${err.stderr ?? ''}` }
  }
}

describe('copy check', () => {
  it('passes on the web app as it stands', () => {
    const { code, out } = run('web/src')
    expect(out).toContain('0 internal label')
    expect(code).toBe(0)
  })

  it('refuses to pass on a directory it cannot really read', () => {
    /* A walk that finds nothing passes every rule. The first version of this check reported zero
     * because its own filter removed what it was looking for. */
    const { code, out } = run('tools')
    expect(code).toBe(2)
    expect(out).toContain('that is not the web app')
  })

  it("does not flag C02's OPFOR-leader invite", () => {
    /* #1014 asks for an allow-list entry for this sentence. It needs none: OPFOR is the right
     * name for the opposing side, so naming their leader is not a violation. This is the test
     * that would fail if a later rule made it one. */
    const { out } = run('web/src')
    expect(out).not.toContain('OPFOR leader')
  })
})
