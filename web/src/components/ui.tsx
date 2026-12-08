import { forwardRef, useState, type ButtonHTMLAttributes, type CSSProperties, type InputHTMLAttributes, type ReactNode } from 'react'
import { AlertTriangle, Eye, EyeOff, Info, XCircle } from 'lucide-react'
import { cn } from '@/lib/utils'
import { buttonClass } from './buttonStyle'

// The BLUFOR web controls, contrast-fixed (DS2 top row): buttons, inputs, notes, panels.

type Variant = 'primary' | 'ghost' | 'danger'


export const Button = forwardRef<HTMLButtonElement, ButtonHTMLAttributes<HTMLButtonElement> & { variant?: Variant; block?: boolean }>(
  function Button({ variant = 'primary', block, className, ...rest }, ref) {
    return (
      <button
        ref={ref}
        className={buttonClass(variant, cn(block && 'w-full', className))}
        {...rest}
      />
    )
  },
)

export const Input = forwardRef<HTMLInputElement, InputHTMLAttributes<HTMLInputElement> & { invalid?: boolean; mono?: boolean }>(
  function Input({ invalid, mono, className, ...rest }, ref) {
    return (
      <input
        ref={ref}
        aria-invalid={invalid || undefined}
        className={cn(
          'h-10 w-full rounded-control border bg-ink px-3 text-[15px] text-fg outline-none transition-colors',
          'focus:border-2 focus:border-link focus:px-[11px] focus-visible:outline-none',
          invalid ? 'border-err' : 'border-control',
          'read-only:border-line read-only:text-muted',
          mono && 'font-mono',
          className,
        )}
        {...rest}
      />
    )
  },
)

export function Field({ label, hint, error, children, htmlFor, required }: { label: string; hint?: ReactNode; error?: string | null; children: ReactNode; htmlFor: string; required?: boolean }) {
  return (
    <div className="flex flex-col gap-1.5">
      <label htmlFor={htmlFor} className="text-[13px] font-medium text-fg/90">
        {label}
        {/* The boards mark a required input with an asterisk (C01). The word is for a screen
          * reader, because an asterisk alone is read as punctuation or skipped entirely. */}
        {required && (
          <>
            <span aria-hidden className="ml-0.5 text-muted">*</span>
            <span className="sr-only"> (required)</span>
          </>
        )}
      </label>
      {children}
      {error ? (
        <p className="flex items-center gap-1.5 text-[13px] text-err" role="alert">
          <AlertTriangle size={14} aria-hidden /> {error}
        </p>
      ) : hint ? (
        <p className="text-[12.5px] leading-snug text-muted">{hint}</p>
      ) : null}
    </div>
  )
}

export function PasswordInput(props: InputHTMLAttributes<HTMLInputElement>) {
  const [shown, setShown] = useState(false)
  return (
    <div className="relative">
      <Input {...props} type={shown ? 'text' : 'password'} className="pr-11" />
      <button
        type="button"
        onClick={() => setShown((s) => !s)}
        className="absolute inset-y-0 right-1 flex w-9 items-center justify-center rounded-control text-muted hover:text-fg"
        aria-label={shown ? 'Hide password' : 'Show password'}
      >
        {shown ? <EyeOff size={18} /> : <Eye size={18} />}
      </button>
    </div>
  )
}

export type Tone = 'info' | 'warn' | 'error'

/** A note: what happens next (info), recommended but not blocking (warn), what failed and how to fix it (error). */
export function Note({ tone, children, className }: { tone: Tone; children: ReactNode; className?: string }) {
  const Icon = tone === 'info' ? Info : tone === 'warn' ? AlertTriangle : XCircle
  return (
    <div
      role={tone === 'error' ? 'alert' : 'status'}
      className={cn(
        'flex items-start gap-2.5 rounded-note border px-3.5 py-2.5 text-[13.5px] leading-snug text-fg',
        tone === 'info' && 'border-info-line bg-info-bg',
        tone === 'warn' && 'border-warn-line bg-warn-bg',
        tone === 'error' && 'border-err-line bg-err-bg',
        className,
      )}
    >
      <Icon
        size={16}
        aria-hidden
        className={cn('mt-px shrink-0', tone === 'info' && 'text-link', tone === 'warn' && 'text-warn', tone === 'error' && 'text-err')}
      />
      <div>{children}</div>
    </div>
  )
}

export function Card({ children, className, style, ...rest }: { children: ReactNode; className?: string; style?: CSSProperties } & Record<string, unknown>) {
  return <div {...rest} style={style} className={cn('rounded-card border border-line bg-panel', className)}>{children}</div>
}

export function MarkTile({ size = 44 }: { size?: number }) {
  return (
    <span
      className="inline-flex items-center justify-center rounded-full bg-mark-tile"
      style={{ width: size, height: size }}
      aria-hidden
    >
      <BluforMark size={size * 0.62} />
    </span>
  )
}

export function BluforMark({ size = 22 }: { size?: number }) {
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" aria-hidden className="text-lime">
      <g fill="currentColor">
        <circle cx="12" cy="5" r="1.9" />
        <circle cx="8.3" cy="11.5" r="1.9" />
        <circle cx="15.7" cy="11.5" r="1.9" />
        <circle cx="4.5" cy="18" r="1.9" />
        <circle cx="12" cy="18" r="1.9" />
        <circle cx="19.5" cy="18" r="1.9" />
      </g>
    </svg>
  )
}

export function Chip({ children, tone = 'neutral', className }: { children: ReactNode; tone?: 'neutral' | 'blue' | 'teal' | 'green' | 'amber' | 'red'; className?: string }) {
  return (
    <span
      className={cn(
        /* min-h, not h: a label longer than the space it gets wraps onto a second line instead of
         * being cut off at a fixed height (CM1's "From an event facts change" at 390 wide, #1034). */
        'inline-flex min-h-6 items-center gap-1.5 rounded-full px-2.5 py-0.5 text-[11.5px] font-bold uppercase leading-tight tracking-wide',
        className,
        tone === 'neutral' && 'bg-raised text-muted',
        tone === 'blue' && 'bg-info-bg text-link',
        tone === 'teal' && 'bg-teal-chip text-blufor',
        tone === 'green' && 'bg-ok-bg text-ok',
        tone === 'amber' && 'bg-warn-bg text-warn',
        tone === 'red' && 'bg-err-bg text-err',
      )}
    >
      {children}
    </span>
  )
}
