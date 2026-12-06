#!/usr/bin/env node
/* Internal labels in user-facing copy (#1013).
 *
 * The boards are named R02, C03b, X01 and so on, and the plan talks about "path B". Those are our
 * words, not a faction leader's. A board id in a sentence tells somebody reading the product that
 * they are looking at a document written for someone else.
 *
 *   node tools/copy-check.mjs            checks web/src
 *   node tools/copy-check.mjs <dir>      checks somewhere else
 *
 * ATTRIBUTES ARE STRIPPED FIRST, and that is the whole trick. My first version skipped any line
 * containing `className`, which is nearly every line that has words on it: with "R02" planted in a
 * heading it reported zero. A filter that removes the thing you are looking for reads exactly like
 * a clean result.
 *
 * #1014 extends this with the OPFOR and promoter rules and runs it in CI.
 */
import { readFileSync, readdirSync, statSync } from 'node:fs'
import { join } from 'node:path'

/* The (?!:\d) is an ISO TIME, not a board. `new Date(`${on}T00:00:00`)` matched "T00" and
 * reported it as an internal label. #1014 is about to put this check in CI, and a check that
 * fails on a date string would block builds on nothing, which is how a gate gets switched off. */
const PATTERN = /\b([A-Z]{1,3}\d{2}[a-z]?)\b(?!:\d)|\bpath\s*B\b|\bpromoter requirement\b/g

/** Everything that reaches a reader: JSX text and string literals, with attributes removed. */
function copyOnly(source) {
  return source
    .replace(/\/\*[\s\S]*?\*\//g, ' ')        // block comments
    .replace(/\/\/[^\n]*/g, ' ')              // line comments
    .replace(/[\w-]+=\{[^}]*\}/g, ' ')        // attr={...}
    .replace(/[\w-]+="[^"]*"/g, ' ')          // attr="..."
    .replace(/[\w-]+='[^']*'/g, ' ')          // attr='...'
}

function* files(dir) {
  for (const name of readdirSync(dir)) {
    const path = join(dir, name)
    if (statSync(path).isDirectory()) {
      if (name !== '__tests__' && name !== 'node_modules') yield* files(path)
    } else if (name.endsWith('.tsx')) {
      yield path
    }
  }
}

const root = process.argv[2] ?? 'web/src'
const hits = []
for (const file of files(root)) {
  const lines = copyOnly(readFileSync(file, 'utf8')).split('\n')
  lines.forEach((line, i) => {
    for (const m of line.matchAll(PATTERN)) {
      hits.push(`${file}:${i + 1}  ${JSON.stringify(m[0])}  |  ${line.trim().slice(0, 80)}`)
    }
  })
}

console.log(`${hits.length} internal label(s) in copy`)
for (const h of hits) console.log('  ', h)
process.exit(hits.length > 0 ? 1 : 0)
