#!/usr/bin/env node
/**
 * Every Playwright spec must LOAD, and there must be tests in them.
 *
 * WHY THIS EXISTS. On 2026-12-07 `screens.spec.ts` imported one name twice. Playwright refuses the
 * whole file for that, so `playwright test --list` reported "0 tests in 0 files" and every
 * screenshot run died, and CI stayed green throughout. CI runs only smoke.spec.ts, and the
 * screenshot step is non-failing on purpose, so nothing that runs on a pull request ever opened the
 * file. A spec could be unparseable on master and nothing said so.
 *
 * This lists every spec without running one. `--list` loads the files and executes no test, so it
 * needs no browser and no stack, and it costs a couple of seconds.
 *
 * FOUR THINGS CAN BE WRONG, and each is checked on its own, because a check that reads only the
 * exit status can pass for the wrong reason:
 *
 *   1. A file did not load. Playwright reports it in the JSON `errors` list with the file named.
 *   2. Nothing was found at all. "0 tests" is what a broken loader prints, and it is also what an
 *      empty directory prints, so zero is a failure and never "nothing to check".
 *   3. A spec file on disk is missing from the listing, or is listed with no tests in it.
 *   4. A spec uses a name it never declares or imports (tsc, see below).
 *
 * It runs the Playwright CLI directly with Node, with no shell and no pipe. A pipe reports the
 * status of its last stage, which is how a failing build was once read as clean.
 *
 * Exit codes: 0 every spec loaded, 1 a finding, 2 could not run the check at all.
 *
 *   node tools/spec-load-check.mjs              check every spec in web/e2e
 *   node tools/spec-load-check.mjs <filter>     pass a filter through (skips check 3)
 */
import { spawnSync } from 'node:child_process'
import { existsSync, readdirSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

const root = join(dirname(fileURLToPath(import.meta.url)), '..')
const web = join(root, 'web')
const cli = join(web, 'node_modules', '@playwright', 'test', 'cli.js')

if (!existsSync(cli)) {
  console.error(`spec-load-check: Playwright is not installed at ${cli}. Run pnpm install in web/.`)
  process.exit(2)
}

const filter = process.argv.slice(2)

const run = spawnSync(process.execPath, [cli, 'test', '--list', '--reporter=json', ...filter], {
  cwd: web,
  encoding: 'utf8',
  maxBuffer: 64 * 1024 * 1024,
})

if (run.error) {
  console.error(`spec-load-check: could not start Playwright: ${run.error.message}`)
  process.exit(2)
}

const problems = []

/** The first line of a message, with the colour codes Playwright adds stripped. */
const firstLine = (text) =>
  String(text ?? '')
    // eslint-disable-next-line no-control-regex
    .replace(/\u001b\[[0-9;]*m/g, '')
    .split('\n')
    .find((l) => l.trim() !== '')
    ?.trim() ?? ''

let listing = null
try {
  listing = JSON.parse(run.stdout)
} catch {
  // Playwright printed no JSON at all. That is itself the finding, so say what it did print.
  problems.push(`Playwright produced no listing. ${firstLine(run.stderr) || firstLine(run.stdout)}`)
}

const countSpecs = (suite) =>
  (suite.specs?.length ?? 0) + (suite.suites ?? []).reduce((n, s) => n + countSpecs(s), 0)

let total = 0
const perFile = new Map()
if (listing) {
  for (const s of listing.suites ?? []) {
    const n = countSpecs(s)
    perFile.set(s.file, n)
    total += n
  }

  // 1. A file that did not load.
  for (const e of listing.errors ?? []) {
    const where = e.location?.file ? ` (${e.location.file.split('/').slice(-2).join('/')}:${e.location.line ?? '?'})` : ''
    problems.push(`a spec did not load${where}: ${firstLine(e.message)}`)
  }

  // 2. Nothing found. Zero is a failure, never "nothing to check".
  if (total === 0) {
    problems.push('0 tests were found. A loader that fails prints exactly this, so it is not a pass.')
  }

  // 3. A spec on disk that is missing, or has nothing in it. Skipped when a filter narrows the run,
  //    and skipped when check 1 already named the file that broke: Playwright stops at the first bad
  //    file, so every other spec is "missing" too, and listing them would blame files that are fine.
  if (filter.length === 0 && (listing.errors ?? []).length === 0) {
    const onDisk = readdirSync(join(web, 'e2e')).filter((f) => f.endsWith('.spec.ts'))
    for (const f of onDisk) {
      if (!perFile.has(f)) problems.push(`${f} is on disk but is not in the listing: it has no tests, or it did not load`)
      else if (perFile.get(f) === 0) problems.push(`${f} loaded but holds no tests`)
    }
  }
}

// The exit status of Playwright is checked on its own, AFTER the reasons above, so the message
// names the file rather than saying only "exit 1".
if (run.status !== 0 && problems.length === 0) {
  problems.push(`Playwright exited ${run.status}. ${firstLine(run.stderr)}`)
}

// 4. A name a spec uses but never declares. Playwright loads such a file without complaint, because
//    the name is looked up only when the test body runs. On 2026-12-07 P01 used `slug` with no
//    declaration, and H03 used `VIPER` it never imported. Both loaded, both passed check 1, and
//    both threw ReferenceError in the screenshot step, which is non-failing, so CI posted no
//    screenshots for a day. tsc reads the names without running anything. Skipped with a filter.
if (filter.length === 0) {
  const tsc = join(web, 'node_modules', 'typescript', 'bin', 'tsc')
  if (!existsSync(tsc)) {
    problems.push(`TypeScript is not installed at ${tsc}, so the specs were not type-checked`)
  } else {
    const t = spawnSync(process.execPath, [tsc, '-p', 'tsconfig.e2e.json'], { cwd: web, encoding: 'utf8' })
    if (t.error) problems.push(`could not start tsc: ${t.error.message}`)
    else if (t.status !== 0) {
      const lines = String(t.stdout).split('\n').filter((l) => l.includes('error TS'))
      // An empty list with a failing exit is still a failure: say what tsc printed.
      if (lines.length === 0) problems.push(`tsc exited ${t.status}. ${firstLine(t.stderr) || firstLine(t.stdout)}`)
      for (const l of lines) problems.push(`spec type error: ${l.trim()}`)
    }
  }
}

if (problems.length > 0) {
  console.error(`spec-load-check: ${problems.length} problem(s)`)
  for (const p of problems) console.error(`  - ${p}`)
  process.exit(1)
}

const files = [...perFile.keys()].sort()
console.log(`spec-load-check: ${total} tests in ${files.length} files loaded (${files.join(', ')})`)
