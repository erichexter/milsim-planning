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

/**
 * What must never reach a reader (#1014). Each entry says WHY, because a rule nobody understands
 * gets an allow-list entry rather than a fix.
 */
const RULES = [
  {
    // The (?!:\d) is an ISO TIME, not a board. `new Date(`${on}T00:00:00`)` matched "T00".
    re: /\b[A-Z]{1,3}\d{2}[a-z]?\b(?!:\d)/g,
    why: 'a board id is our word for a screen, not a faction leader\'s',
  },
  { re: /\bpath\s*B\b/gi, why: 'a plan document term, meaningless to a leader' },
  { re: /\bpromoter\b/gi, why: 'Hex: nothing in the product may require a promoter' },
  { re: /\bRed Cell\b/g, why: 'the opposing side is OPFOR' },
  { re: /\bopponent side\b/gi, why: 'the opposing side is OPFOR' },
  { re: /\bDiscord export\b/gi, why: 'the import reads a Discord paste, not an export' },
  { re: /\b8 characters\b/gi, why: 'the password rule is ten, and the old number is still in the plan' },
]

/**
 * Copy allowed to contain a word another rule bans, with the reason.
 *
 * EMPTY ON PURPOSE. #1014 asks for an allow-list for C02's unticked OPFOR-leader invite. With
 * these rules that sentence trips nothing: OPFOR is the right name for the opposing side, so
 * naming their leader is not a violation. I emptied the list and ran the check to be sure.
 *
 * An entry for a rule that does not exist is worse than no entry. It tells the next reader that
 * OPFOR-leader copy is banned, and they write around a rule nobody wrote. The mechanism stays
 * because the next real exception needs somewhere to go.
 */
const ALLOWED = []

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
let scanned = 0

for (const file of files(root)) {
  scanned++
  const lines = copyOnly(readFileSync(file, 'utf8')).split('\n')
  lines.forEach((line, i) => {
    /* An allowed phrase is removed BEFORE the rules run, rather than filtered after. Filtering
     * after would also hide a second, real hit on the same line. */
    let text = line
    for (const ok of ALLOWED) text = text.split(ok.text).join(' ')

    for (const rule of RULES) {
      rule.re.lastIndex = 0
      for (const m of text.matchAll(rule.re)) {
        hits.push(`${file}:${i + 1}  ${JSON.stringify(m[0])}  ${rule.why}\n      ${line.trim().slice(0, 90)}`)
      }
    }
  })
}

/* A WALK THAT FINDS NOTHING PASSES EVERY RULE. The first version of this check reported zero
 * because its filter removed the thing it was looking for, so the count is asserted. */
if (scanned < 5) {
  console.error(`copy-check read only ${scanned} file(s) under ${root}; that is not the web app`)
  process.exit(2)
}

console.log(`${hits.length} internal label(s) in copy`)
for (const h of hits) console.log('  ', h)
process.exit(hits.length > 0 ? 1 : 0)
