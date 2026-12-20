import { WifiOff } from 'lucide-react'
import { useOnline } from '@/hooks/useOnline'

/**
 * X01: Planning is online only. While offline, a banner says so; screens turn Save, Publish, Send and
 * Schedule off (useOnline) and keep unsaved text on the device (useUnsavedChanges). It sits above any
 * div dialog scrim (z-30/z-40) so it stays readable (review 2, Minor 25).
 *
 * `inTopLayer` (M2 review M1): a native modal <dialog> ("Leave without saving?") and its ::backdrop are
 * in the browser's TOP LAYER, and no z-index paints above the top layer. So the page banner went under
 * the dialog's scrim at 3.48:1. The dialog renders this second copy inside itself, fixed to the same
 * place under the header. It is then in the top layer too, painted above the backdrop at full contrast.
 * The page copy under the backdrop is inert while the modal is open, so a screen reader hears one banner.
 */
export function OfflineBanner({ inTopLayer = false }: { inTopLayer?: boolean } = {}) {
  const online = useOnline()
  if (online) return null
  return (
    <div
      data-testid={inTopLayer ? 'offline-banner-top' : 'offline-banner'}
      className={inTopLayer ? 'fixed inset-x-0 top-14 z-[60] px-4 pt-3 text-left md:px-6' : 'sticky top-14 z-[60] px-4 pt-3 md:px-6'}
    >
      <div role="status" className="flex items-center gap-3 rounded-note border border-warn-line bg-warn-bg px-4 py-2.5 text-[14px] text-fg">
        <WifiOff size={18} aria-hidden className="shrink-0 text-warn" />
        <span>You are offline. Reconnect to keep editing — changes you have not saved are kept on this page.</span>
      </div>
    </div>
  )
}
