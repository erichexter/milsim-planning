#!/usr/bin/env node
/* `pnpm shots [BOARD...]` (#985)
 *
 * One board ID in, two PNGs out: <ID>-1440.png and <ID>-390.png, written next to the exported
 * board PNGs so a reviewer can put the two side by side without working out which shot is which.
 *
 *   pnpm shots            every board the harness knows
 *   pnpm shots A01 DS2    just those two
 *
 * It needs a running stack. PLANNING_URL points at it; without one it says so and stops, rather
 * than letting Playwright fail with a connection error that reads like a broken test.
 */
import { spawnSync } from 'node:child_process'
import { existsSync, mkdirSync, readdirSync } from 'node:fs'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const here = dirname(fileURLToPath(import.meta.url))
const web = resolve(here, '../web')
const out = process.env.SHOTS_DIR ?? resolve(here, '../design/2026-12/m0-screens')

const boards = process.argv.slice(2).map((x) => x.toUpperCase())

if (!process.env.PLANNING_URL) {
  console.error(
    'shots: PLANNING_URL is not set, so there is nothing to photograph.\n' +
      '\n' +
      '  docker compose up -d --build --wait planning-pg fake-tracking\n' +
      '  docker compose up -d --build edge planning\n' +
      '  export PLANNING_URL=http://127.0.0.1:$(docker compose port edge 80 | sed "s/.*://")\n',
  )
  process.exit(2)
}

mkdirSync(out, { recursive: true })
const before = new Set(existsSync(out) ? readdirSync(out) : [])

/* Reuse the runner's pnpm when there is one ($PNPM in CI), rather than pulling it down again for
 * every run on a shared box. */
const pnpm = (process.env.PNPM ?? 'npx --yes pnpm@10.11.0').split(/\s+/)

const result = spawnSync(
  pnpm[0],
  [...pnpm.slice(1), 'exec', 'playwright', 'test', 'e2e/screens.spec.ts', '--reporter=line'],
  {
    cwd: web,
    stdio: 'inherit',
    env: { ...process.env, SCREENSHOTS_DIR: out, SHOTS_BOARDS: boards.join(',') },
  },
)

if (result.status !== 0) process.exit(result.status ?? 1)

/* Report what actually landed on disk.
 *
 * Playwright exiting 0 does not mean a screenshot was written: every board can be skipped, by a
 * filter that matched nothing or a describe that never ran, and the run still passes. Asking the
 * directory is the only answer that cannot be wrong, and an empty one is an error -- a review
 * against screenshots that were never taken is worse than no screenshots. */
const written = readdirSync(out)
  .filter((f) => f.endsWith('.png') && (!before.has(f) || boards.length > 0))
  .sort()

if (written.length === 0) {
  console.error(`shots: Playwright passed but wrote nothing to ${out}.`)
  process.exit(1)
}

console.log(`\n${written.length} file(s) in ${out}:`)
for (const f of written) console.log(`  ${f}`)
