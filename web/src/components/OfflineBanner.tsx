import { WifiOff } from 'lucide-react'
import { useOnline } from '@/hooks/useOnline'

/**
 * X01: Planning is online only. While offline, a banner says so; screens turn Save, Publish, Send and
 * Schedule off (useOnline) and keep unsaved text on the device (useUnsavedChanges). It sits above any
 * dialog scrim so it stays readable (review 2, Minor 25).
 */
export function OfflineBanner() {
  const online = useOnline()
  if (online) return null
  return (
    <div className="sticky top-14 z-[60] px-4 pt-3 md:px-6">
      <div role="status" className="flex items-center gap-3 rounded-[10px] border border-warn-line bg-warn-bg px-4 py-2.5 text-[14px] text-fg">
        <WifiOff size={18} aria-hidden className="shrink-0 text-warn" />
        <span>You are offline. Reconnect to keep editing — changes you have not saved are kept on this page.</span>
      </div>
    </div>
  )
}
