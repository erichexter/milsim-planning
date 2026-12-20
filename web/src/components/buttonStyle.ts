import { cn } from '@/lib/utils'

type Variant = 'primary' | 'ghost' | 'danger'

/**
 * The button's look, on its own, so a LINK can wear it without a second copy of the styling.
 *
 * A landing page's calls to action are links, not buttons: they go somewhere, and people expect
 * middle-click, open-in-new-tab and a sensible announcement from a screen reader. Rendering them
 * as <button onClick={navigate}> takes all of that away. Rendering them as <Link> with the classes
 * pasted in would leave two definitions of what a button looks like, and one of them would drift.
 */
export function buttonClass(variant: Variant = 'primary', className?: string) {
  return cn(
    'inline-flex h-10 items-center justify-center gap-2 rounded-control px-5 text-[15px] font-semibold transition-colors no-underline',
    'disabled:cursor-not-allowed',
    variant === 'primary' && 'bg-button text-white hover:bg-button-hover disabled:bg-button-off disabled:text-button-off-fg',
    variant === 'ghost' && 'border border-line bg-panel text-fg hover:bg-raised disabled:text-muted',
    variant === 'danger' && 'border border-danger-line bg-err-bg text-err hover:bg-danger-hover disabled:opacity-60',
    className,
  )
}

export type { Variant }
