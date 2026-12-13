import { useEffect, useState } from 'react'
import { fetchStoreLinks, isStoreUrl, type StoreLinks } from '../lib/storeLinks'

/**
 * P04's "Get BLUFOR Tracking" (#1385): the one thing a player who joined must do before the field, with the
 * App Store and Google Play links. The links come from the server (Send:AppStoreUrl / Send:PlayStoreUrl, the
 * same ones the player email carries). With no links the card is not shown at all: a card that says "get the
 * app" and has no way to get it is worse than none, and the server logs storeLinks.notConfigured.
 */
export function GetTrackingCard({ side, leader, sent }: { side: string; leader: string; sent: boolean }) {
  const [links, setLinks] = useState<StoreLinks | null>(null)

  useEffect(() => {
    let live = true
    void fetchStoreLinks().then((l) => { if (live) setLinks(l) })
    return () => { live = false }
  }, [])

  if (!links || !isStoreUrl(links.appStore) || !isStoreUrl(links.playStore)) return null

  return (
    <section className="mt-4 rounded-control border border-ok bg-ok-bg p-4" data-testid="get-tracking">
      <h2 className="text-[15px] font-semibold text-fg">Get BLUFOR Tracking</h2>
      <p className="mt-1 text-[13.5px] text-fg">
        {sent
          ? `Sign in with the same account. Your squad is there now.`
          : `Sign in with the same account. Your squad shows up there when ${leader} sends ${side}.`}
      </p>
      <p className="mt-2 flex flex-wrap gap-x-6 gap-y-1 text-[13.5px] font-semibold">
        <a href={links.appStore} target="_blank" rel="noopener noreferrer" className="text-link">App Store</a>
        <a href={links.playStore} target="_blank" rel="noopener noreferrer" className="text-link">Google Play</a>
      </p>
    </section>
  )
}
