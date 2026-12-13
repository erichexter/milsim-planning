import { publicGet } from './api'

/** The App Store and Google Play links for "Get BLUFOR Tracking" (#1385). Both null when the server has none. */
export interface StoreLinks { appStore: string | null; playStore: string | null }

/* ONE FETCH PER PAGE LOAD. The links are server settings and do not change while a page is open. A failed fetch
   is forgotten, so the next card asks again. */
let pending: Promise<StoreLinks | null> | null = null

export function fetchStoreLinks(): Promise<StoreLinks | null> {
  pending ??= publicGet<StoreLinks>('/store-links').catch(() => {
    pending = null
    return null
  })
  return pending
}

/** Test hook: forget the cached answer. */
export function resetStoreLinks(): void {
  pending = null
}

/** Only an https address is a link. Anything else is no link, never a broken one. */
export const isStoreUrl = (u: string | null | undefined): u is string => {
  if (!u) return false
  try {
    return new URL(u).protocol === 'https:'
  } catch {
    return false
  }
}
