import { TRACKING_URL } from '@/components/AppShell'

/** One game in Tracking web (route `/events/:id` under `/airsoft/`), or the Games list when the id is not known (#1372). */
export function trackingGameUrl(trackingEventId: string | null | undefined): string {
  return trackingEventId ? `${TRACKING_URL}events/${encodeURIComponent(trackingEventId)}` : TRACKING_URL
}
