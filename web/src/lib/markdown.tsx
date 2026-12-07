import { Fragment, type ReactNode } from 'react'
import { safeHref } from './safeHref'

/**
 * A small, SAFE Markdown renderer for the briefing (B01 preview, B02 player view, B04 print).
 *
 * WHY our own and not a library: the briefing is written by one person and read by 200. A renderer
 * that turns text into an HTML string and injects it makes every bug in the strip a script in a
 * player's browser. This one builds React elements only, so text is always escaped by React, and there
 * is no `dangerouslySetInnerHTML` anywhere. The API also strips raw HTML when a section is saved; this
 * is the second wall, for data that was stored before that rule.
 *
 * It reads what the editor's toolbar writes: headings (#, ##, ###), bullet and numbered lists,
 * paragraphs, **bold**, *italic*, [links](url) and <https://autolinks>. Anything else shows as text.
 */

const INLINE = /\*\*([^*]+)\*\*|\*([^*\s][^*]*)\*|\[([^\]]+)\]\(([^)\s]+)\)|<((?:https?:\/\/|mailto:)[^>\s]+)>/g

function link(href: string, label: ReactNode, key: string) {
  const safe = safeHref(href)
  // An unsafe target is shown as its label, not as a dead or dangerous link.
  if (!safe) return <Fragment key={key}>{label}</Fragment>
  return (
    <a key={key} href={safe} target="_blank" rel="noopener noreferrer" className="text-link underline underline-offset-2">
      {label}
    </a>
  )
}

function inline(text: string, keyBase: string): ReactNode[] {
  const out: ReactNode[] = []
  let last = 0
  let n = 0
  for (const m of text.matchAll(INLINE)) {
    const at = m.index ?? 0
    if (at > last) out.push(text.slice(last, at))
    const key = `${keyBase}-${n++}`
    if (m[1] !== undefined) out.push(<strong key={key}>{inline(m[1], key)}</strong>)
    else if (m[2] !== undefined) out.push(<em key={key}>{inline(m[2], key)}</em>)
    else if (m[3] !== undefined) out.push(link(m[4], inline(m[3], key), key))
    else out.push(link(m[5], m[5], key))
    last = at + m[0].length
  }
  if (last < text.length) out.push(text.slice(last))
  return out
}

type Block =
  | { kind: 'h'; level: 1 | 2 | 3; text: string }
  | { kind: 'ul' | 'ol'; items: string[] }
  | { kind: 'p'; text: string }

function blocks(source: string): Block[] {
  const out: Block[] = []
  let para: string[] = []
  const flush = () => {
    if (para.length) out.push({ kind: 'p', text: para.join(' ') })
    para = []
  }
  for (const raw of source.replace(/\r\n?/g, '\n').split('\n')) {
    const line = raw.trimEnd()
    const heading = /^(#{1,3})\s+(.*)$/.exec(line)
    const bullet = /^\s*[-*•]\s+(.*)$/.exec(line)
    const number = /^\s*\d+[.)]\s+(.*)$/.exec(line)
    if (!line.trim()) flush()
    else if (heading) {
      flush()
      out.push({ kind: 'h', level: heading[1].length as 1 | 2 | 3, text: heading[2] })
    } else if (bullet || number) {
      flush()
      const kind = bullet ? 'ul' : 'ol'
      const text = (bullet ?? number)![1]
      const prev = out[out.length - 1]
      if (prev && prev.kind === kind) prev.items.push(text)
      else out.push({ kind, items: [text] })
    } else para.push(line.trim())
  }
  flush()
  return out
}

const HEADING = {
  1: 'mb-2 mt-5 text-xl font-bold text-fg first:mt-0',
  2: 'mb-2 mt-5 text-lg font-bold text-fg first:mt-0',
  3: 'mb-1 mt-4 text-base font-bold text-fg first:mt-0',
} as const

export function Markdown({ source, className }: { source: string; className?: string }) {
  const list = blocks(source)
  return (
    <div className={className} data-testid="markdown">
      {list.map((b, i) => {
        const key = `b${i}`
        if (b.kind === 'h') {
          const Tag = (`h${b.level + 1}` as 'h2' | 'h3' | 'h4')
          return <Tag key={key} className={HEADING[b.level]}>{inline(b.text, key)}</Tag>
        }
        if (b.kind === 'p') return <p key={key} className="mb-3 leading-relaxed text-fg">{inline(b.text, key)}</p>
        const Tag = b.kind
        return (
          <Tag key={key} className={b.kind === 'ul' ? 'mb-3 list-disc pl-6 text-fg' : 'mb-3 list-decimal pl-6 text-fg'}>
            {b.items.map((t, j) => <li key={j} className="mb-1 leading-relaxed">{inline(t, `${key}-${j}`)}</li>)}
          </Tag>
        )
      })}
    </div>
  )
}
