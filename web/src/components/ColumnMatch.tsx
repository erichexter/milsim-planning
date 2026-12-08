import { Chip } from '@/components/ui'
import {
  FIELD_CHOICES, fieldLabel, requiredness,
  type ColumnMapping, type MatchConfidence, type Overrides, type RosterField,
} from '@/lib/importApi'
import { cn } from '@/lib/utils'

/** How sure the matcher is, in the leader's words. The boards print SURE next to a matched column. */
export function Confidence({ level }: { level: MatchConfidence }) {
  if (level === 'High') return <Chip tone="green">Sure</Chip>
  if (level === 'Medium') return <Chip tone="blue">Likely</Chip>
  if (level === 'Low') return <Chip tone="amber">Check this</Chip>
  return <Chip tone="neutral">Your choice</Chip>
}

/**
 * The read-only "Columns matched" panel on the wizard's third step.
 *
 * A column holding card digits or a billing address is shown as ignored, in the warning color and
 * with no example values: the server never sends them, so there is nothing here to leak.
 */
export function ColumnsMatched({ columns }: { columns: ColumnMapping[] }) {
  return (
    <dl className="m-0 grid gap-x-8 gap-y-4 sm:grid-cols-2 lg:grid-cols-3" data-testid="columns-matched">
      {columns.map((c) => (
        <div key={c.index} className="min-w-0">
          <dt className="truncate font-mono text-[12.5px] text-muted">{c.sourceColumn}</dt>
          {c.isLocked ? (
            <dd className="m-0 mt-0.5 text-[14px] text-warn">&rarr; Ignored, never stored</dd>
          ) : (
            <>
              <dd className="m-0 mt-0.5 truncate text-[14px]">&rarr; {fieldLabel(c.field)}</dd>
              <div className="mt-1"><Confidence level={c.confidence} /></div>
            </>
          )}
        </div>
      ))}
    </dl>
  )
}

/**
 * "Match columns" (board R03): one row per column in the leader's file, with the field it was
 * matched to and a dropdown to correct it.
 *
 * <p>The EXAMPLE VALUES column is what makes the guess checkable. A leader cannot tell a callsign
 * column from a nickname column by its header, and this screen exists so they do not have to.</p>
 */
export function ColumnMatchTable({
  columns, overrides, onChange,
}: {
  columns: ColumnMapping[]
  overrides: Overrides
  onChange: (index: number, field: RosterField) => void
}) {
  return (
    <table className="w-full min-w-[720px] border-collapse text-left" data-testid="column-match">
      <thead>
        <tr className="border-b border-line text-[11.5px] uppercase tracking-wider text-muted">
          <th className="px-4 py-3 font-semibold">Column in your file</th>
          <th className="px-4 py-3 font-semibold">Example values</th>
          <th className="px-4 py-3 font-semibold">Roster field</th>
          <th className="px-4 py-3 font-semibold" />
        </tr>
      </thead>
      <tbody data-testid="column-rows">
        {columns.map((c) => {
          const field = overrides[c.index] ?? c.field
          const mark = requiredness(field)
          return (
            <tr key={c.index} className="border-b border-line last:border-0">
              <td className="px-4 py-3 font-mono text-[13.5px]">{c.sourceColumn}</td>
              <td className="max-w-[320px] truncate px-4 py-3 text-[13.5px] text-muted">
                {c.isLocked ? 'Hidden: payment or private details' : c.exampleValues.join(', ') || '—'}
              </td>
              <td className="px-4 py-3">
                {c.isLocked ? (
                  <span className="text-[14px] text-warn">Ignored, never stored</span>
                ) : (
                  <select
                    aria-label={`Roster field for ${c.sourceColumn}`}
                    value={field}
                    onChange={(e) => { onChange(c.index, e.target.value as RosterField) }}
                    className={cn(
                      'h-9 rounded-control border border-control bg-ink px-2 text-[14px] text-fg',
                      'focus:border-link focus-visible:outline-none',
                    )}
                  >
                    {FIELD_CHOICES.map((o) => (
                      <option key={o.value} value={o.value}>{o.label}</option>
                    ))}
                  </select>
                )}
              </td>
              <td className="px-4 py-3 text-right">
                {mark === 'required' && <Chip tone="neutral">Required</Chip>}
                {mark === 'optional' && <Chip tone="neutral">Optional</Chip>}
              </td>
            </tr>
          )
        })}
      </tbody>
    </table>
  )
}
