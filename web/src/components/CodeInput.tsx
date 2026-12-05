import { useRef, type ClipboardEvent, type KeyboardEvent } from 'react'
import { cn } from '@/lib/utils'

/**
 * Six boxes for the 6-digit email code (P02b). Typing moves on, Backspace moves back, and pasting
 * "481 205" or "481205" fills all six. Digits only.
 */
export function CodeInput({ value, onChange, disabled, invalid }: { value: string; onChange: (v: string) => void; disabled?: boolean; invalid?: boolean }) {
  const refs = useRef<Array<HTMLInputElement | null>>([])
  const digits = Array.from({ length: 6 }, (_, i) => value[i] ?? '')

  const setAt = (i: number, d: string) => {
    const arr = digits.slice()
    arr[i] = d
    onChange(arr.join('').replace(/\s/g, ''))
  }

  const onInput = (i: number, raw: string) => {
    const only = raw.replace(/\D/g, '')
    if (only.length > 1) {
      onChange((digits.slice(0, i).join('') + only).slice(0, 6))
      refs.current[Math.min(5, i + only.length)]?.focus()
      return
    }
    setAt(i, only)
    if (only && i < 5) refs.current[i + 1]?.focus()
  }

  const onKeyDown = (i: number, e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'Backspace' && !digits[i] && i > 0) {
      e.preventDefault()
      setAt(i - 1, '')
      refs.current[i - 1]?.focus()
    } else if (e.key === 'ArrowLeft' && i > 0) refs.current[i - 1]?.focus()
    else if (e.key === 'ArrowRight' && i < 5) refs.current[i + 1]?.focus()
  }

  const onPaste = (e: ClipboardEvent<HTMLInputElement>) => {
    const only = e.clipboardData.getData('text').replace(/\D/g, '').slice(0, 6)
    if (!only) return
    e.preventDefault()
    onChange(only)
    refs.current[Math.min(5, only.length)]?.focus()
  }

  return (
    <div className="flex gap-2.5" role="group" aria-label="6-digit code">
      {digits.map((d, i) => (
        <input
          key={i}
          ref={(el) => {
            refs.current[i] = el
          }}
          aria-label={`Digit ${i + 1}`}
          inputMode="numeric"
          autoComplete={i === 0 ? 'one-time-code' : 'off'}
          maxLength={6}
          value={d}
          disabled={disabled}
          onChange={(e) => onInput(i, e.target.value)}
          onKeyDown={(e) => onKeyDown(i, e)}
          onPaste={onPaste}
          className={cn(
            'h-14 w-full min-w-0 max-w-[52px] rounded-[10px] border bg-ink text-center font-mono text-[24px] font-bold text-fg outline-none',
            'focus:border-2 focus:border-link',
            invalid ? 'border-err' : 'border-control',
          )}
        />
      ))}
    </div>
  )
}
