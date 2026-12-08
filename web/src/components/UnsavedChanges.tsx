import { useEffect, useRef } from 'react'
import { useBlocker } from 'react-router'
import { X } from 'lucide-react'
import { Button } from './ui'
import { useOnline } from '@/hooks/useOnline'
import { OfflineBanner } from './OfflineBanner'

/**
 * "Leave without saving?" (X01). A native <dialog> (modal, Escape closes, focus stays inside): no
 * library that injects <style> tags, which the CSP (style-src 'self') would block. Stay on page is the
 * default and the safe choice.
 */
export function LeaveDialog({ blocker, what }: { blocker: ReturnType<typeof useBlocker>; what: string }) {
  const online = useOnline()
  const ref = useRef<HTMLDialogElement>(null)
  const open = blocker.state === 'blocked'

  useEffect(() => {
    const d = ref.current
    if (!d) return
    if (open && !d.open) {
      if (typeof d.showModal === 'function') d.showModal()
      else d.setAttribute('open', '')
      document.getElementById('leave-stay')?.focus()
    } else if (!open && d.open) {
      if (typeof d.close === 'function') d.close()
      else d.removeAttribute('open')
    }
  }, [open])

  return (
    <dialog
      ref={ref}
      aria-labelledby="leave-title"
      onCancel={(e) => {
        e.preventDefault()
        blocker.reset?.()
      }}
      className="m-auto w-[calc(100vw-32px)] max-w-[520px] rounded-dialog border border-line bg-panel p-6 text-fg shadow-2xl backdrop:bg-black/55"
    >
      {open && (
        <>
          {/* The offline banner, in the top layer with this dialog (M2 review M1; see OfflineBanner). */}
          <OfflineBanner inTopLayer />
          <div className="flex items-start justify-between gap-4">
            <h2 id="leave-title" className="m-0 text-[21px] font-bold">
              Leave without saving?
            </h2>
            <button type="button" aria-label="Close" className="text-muted hover:text-fg" onClick={() => blocker.reset?.()}>
              <X size={20} />
            </button>
          </div>
          <p className="mt-3 text-[15px] leading-relaxed">Your changes to “{what}” are not saved. If you leave, they are lost.</p>
          {!online && (
            <p className="mt-3 text-[14px] leading-relaxed text-muted">
              You are offline: Save draft is off until you reconnect. Your text is kept on this device, even if the tab closes.
            </p>
          )}
          <div className="mt-8 flex flex-wrap justify-end gap-3">
            <Button variant="danger" onClick={() => blocker.proceed?.()}>
              Leave and lose
            </Button>
            <Button id="leave-stay" onClick={() => blocker.reset?.()}>
              Stay on page
            </Button>
          </div>
        </>
      )}
    </dialog>
  )
}
