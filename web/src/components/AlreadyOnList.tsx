import { AlertTriangle } from 'lucide-react'
import { cn } from '@/lib/utils'

/**
 * Board C03d (#1147): the import names people who are already open places on this side.
 *
 * <p>It appears in the middle of an import the leader has already started, so it ASKS rather than
 * decides. Two real people can share a name: refusing the second one silently is its own fault,
 * and adding every name twice is the fault this fixes. "Skip these" is the default, and the
 * parent starts it that way.</p>
 *
 * <p>A radio pair, not two buttons that commit. The leader still presses the page's own Create or
 * Import button, so this choice can be changed until then.</p>
 */
export function AlreadyOnListChoice({
  names, side, newCount, totalCount, addAnyway, onChange,
}: {
  /** The places' names as the list shows them. */
  names: string[]
  side: string
  /** Places this import adds if the leader skips the matches. */
  newCount: number
  /** Places this import adds if the leader adds them anyway. */
  totalCount: number
  addAnyway: boolean
  onChange: (addAnyway: boolean) => void
}) {
  if (names.length === 0) return null
  const choices = [
    {
      add: false,
      title: 'Skip these',
      hint: newCount === 1
        ? 'Add only the 1 new name. Nobody appears twice.'
        : `Add only the ${newCount} new names. Nobody appears twice.`,
    },
    {
      add: true,
      title: 'Add them anyway',
      hint: `Add all ${totalCount}. Use this when a second person has the same name.`,
    },
  ]
  return (
    <section
      data-testid="already-on-list"
      aria-labelledby="already-on-list-title"
      className="mt-4 rounded-card border border-warn-line bg-warn-bg p-5"
    >
      <div className="flex items-start gap-3">
        <AlertTriangle size={18} aria-hidden className="mt-0.5 shrink-0 text-warn" />
        <div className="min-w-0 flex-1">
          <h2 id="already-on-list-title" className="m-0 text-[15px] font-bold">
            {names.length === 1 ? '1 name is already on the list' : `${names.length} names are already on the list`}
          </h2>
          <p className="mt-1 m-0 text-[13.5px] text-muted">
            {names.length === 1 ? 'It matches an open place' : 'Each one matches an open place'} on {side}. Two
            people can share a name, so tell us which you mean.
          </p>
          <p className="mt-3 m-0 text-[14px] font-semibold" data-testid="already-on-list-names">
            {names.join(' · ')}
          </p>
          <div className="mt-4 grid gap-3 sm:grid-cols-2" role="radiogroup" aria-label="Names already on the list">
            {choices.map((c) => {
              const on = addAnyway === c.add
              return (
                <button
                  key={c.title}
                  type="button"
                  role="radio"
                  aria-checked={on}
                  onClick={() => { onChange(c.add) }}
                  className={cn(
                    'flex items-start gap-3 rounded-card border p-3.5 text-left transition-colors',
                    on ? 'border-link bg-info-bg' : 'border-line bg-panel hover:bg-raised',
                  )}
                >
                  <span className={cn('mt-0.5 grid h-[18px] w-[18px] shrink-0 place-items-center rounded-full border',
                    on ? 'border-link bg-link' : 'border-control')}>
                    {on && <span className="h-[6px] w-[6px] rounded-full bg-white" />}
                  </span>
                  <span className="min-w-0">
                    <span className="block text-[14px] font-semibold">{c.title}</span>
                    <span className="block text-[12.5px] text-muted">{c.hint}</span>
                  </span>
                </button>
              )
            })}
          </div>
          <p className="mt-3 m-0 text-[12.5px] text-muted">
            A claimed place, a declined place or a place on OPFOR does not count as a match.
          </p>
        </div>
      </div>
    </section>
  )
}
